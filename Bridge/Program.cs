using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using System.Net.Http;
using System.Collections.Generic;
using System.Threading;
using System.Linq;

namespace CopyTradeBridge
{
    class Program
    {
        private static TcpListener? _tcpListener;
        private static TcpListener? _guiListener;
        private static HttpClient? _httpClient;
        private static string _unityApiUrl = "https://api.unity.finance"; // Replace with actual API URL
        private static string _apiKey = ""; // Set your API key
        private static bool _isRunning = true;
        private static readonly object _lockObject = new object();
        private static int _port = 8888;
        private static int _guiPort = 8889;
        private static List<TcpClient> _guiClients = new List<TcpClient>();

        // Symbol mapping (MT4/5 symbol -> Unity.Finance symbol)
        private static readonly Dictionary<string, string> SymbolMapping = new Dictionary<string, string>
        {
            { "EURUSD", "EURUSD" },
            { "GBPUSD", "GBPUSD" },
            { "USDJPY", "USDJPY" },
            { "AUDUSD", "AUDUSD" },
            { "USDCAD", "USDCAD" }
        };

        // Volume ratios (can be customized per symbol)
        private static readonly Dictionary<string, double> VolumeRatios = new Dictionary<string, double>
        {
            { "EURUSD", 1.0 },
            { "GBPUSD", 1.0 },
            { "USDJPY", 1.0 },
            { "AUDUSD", 1.0 },
            { "USDCAD", 1.0 }
        };

        static async Task Main(string[] args)
        {
            Console.WriteLine("Copy Trading Bridge Starting...");
            Console.WriteLine($"Listening on port {_port}");

            // Initialize HTTP client for Unity.Finance API
            _httpClient = new HttpClient();
            _httpClient.Timeout = TimeSpan.FromSeconds(30);
            
            if (!string.IsNullOrEmpty(_apiKey))
            {
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {_apiKey}");
            }

            // Start TCP listener for MT4/5
            _tcpListener = new TcpListener(IPAddress.Any, _port);
            _tcpListener.Start();

            // Start TCP listener for GUI
            _guiListener = new TcpListener(IPAddress.Any, _guiPort);
            _guiListener.Start();

            Console.WriteLine("Bridge is ready.");
            Console.WriteLine($"MT4/5 listener on port {_port}");
            Console.WriteLine($"GUI listener on port {_guiPort}");

            // Accept MT4/5 connections
            _ = Task.Run(async () =>
            {
                while (_isRunning)
                {
                    try
                    {
                        var client = await _tcpListener.AcceptTcpClientAsync();
                        Console.WriteLine($"MT4/5 client connected: {client.Client.RemoteEndPoint}");
                        _ = Task.Run(() => HandleClient(client));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error accepting MT4/5 client: {ex.Message}");
                    }
                }
            });

            // Accept GUI connections
            while (_isRunning)
            {
                try
                {
                    var guiClient = await _guiListener.AcceptTcpClientAsync();
                    Console.WriteLine($"GUI client connected: {guiClient.Client.RemoteEndPoint}");
                    lock (_lockObject)
                    {
                        _guiClients.Add(guiClient);
                    }
                    _ = Task.Run(() => HandleGUIClient(guiClient));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error accepting GUI client: {ex.Message}");
                }
            }
        }

        static async Task HandleClient(TcpClient client)
        {
            var stream = client.GetStream();
            var buffer = new byte[4096];
            var messageBuilder = new StringBuilder();

            try
            {
                while (client.Connected && _isRunning)
                {
                    int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                    if (bytesRead == 0)
                        break;

                    string data = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    messageBuilder.Append(data);

                    // Process complete messages (delimited by newline)
                    string content = messageBuilder.ToString();
                    int newlineIndex;
                    while ((newlineIndex = content.IndexOf('\n')) >= 0)
                    {
                        string message = content.Substring(0, newlineIndex).Trim();
                        if (!string.IsNullOrEmpty(message))
                        {
                            await ProcessMessage(message);
                        }
                        content = content.Substring(newlineIndex + 1);
                    }
                    messageBuilder.Clear();
                    messageBuilder.Append(content);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling client: {ex.Message}");
            }
            finally
            {
                client.Close();
                Console.WriteLine("MT4/5 client disconnected");
            }
        }

        static async Task ProcessMessage(string jsonMessage)
        {
            try
            {
                Console.WriteLine($"Received from MT4/5: {jsonMessage}");

                var tradeData = JsonConvert.DeserializeObject<dynamic>(jsonMessage);
                if (tradeData == null)
                {
                    Console.WriteLine("Failed to parse trade message");
                    return;
                }

                string messageType = tradeData.type?.ToString() ?? "";

                if (messageType == "TRADE" || messageType == "POSITION")
                {
                    await ForwardToUnityFinance(tradeData);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error processing message: {ex.Message}");
            }
        }

        static async Task ForwardToUnityFinance(dynamic tradeData)
        {
            int maxRetries = 3;
            int retryDelay = 1000; // milliseconds

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    string mtSymbol = tradeData.symbol?.ToString() ?? "";
                    
                    // Map symbol
                    if (!SymbolMapping.TryGetValue(mtSymbol, out string? unitySymbol))
                    {
                        Console.WriteLine($"Warning: Symbol {mtSymbol} not mapped. Using original symbol.");
                        unitySymbol = mtSymbol;
                    }

                    // Get volume ratio
                    double volumeRatio = VolumeRatios.TryGetValue(mtSymbol, out double ratio) ? ratio : 1.0;
                    double originalVolume = Convert.ToDouble(tradeData.volume?.ToString() ?? "0");
                    double adjustedVolume = originalVolume * volumeRatio;

                    // Determine order type
                    string orderType = tradeData.orderType?.ToString() ?? "MARKET";
                    string dealType = tradeData.dealType?.ToString() ?? tradeData.positionType?.ToString() ?? "BUY";

                    // Create Unity.Finance API request
                    var unityRequest = new
                    {
                        symbol = unitySymbol,
                        side = dealType.ToUpper(), // BUY or SELL
                        type = orderType.ToUpper(), // MARKET, LIMIT, STOP
                        quantity = adjustedVolume,
                        price = tradeData.price != null ? Convert.ToDouble(tradeData.price.ToString()) : (double?)null,
                        clientOrderId = $"MT_{tradeData.ticket}"
                    };

                    string requestJson = JsonConvert.SerializeObject(unityRequest);
                    Console.WriteLine($"Sending to Unity.Finance (attempt {attempt}): {requestJson}");

                    var content = new StringContent(requestJson, Encoding.UTF8, "application/json");
                    var response = await _httpClient!.PostAsync($"{_unityApiUrl}/api/v1/orders", content);
                    
                    string responseBody = await response.Content.ReadAsStringAsync();

                    if (response.IsSuccessStatusCode)
                    {
                        Console.WriteLine($"✓ Order successfully sent to Unity.Finance. Response: {responseBody}");
                        
                        // Notify GUI if connected
                        await NotifyGUI(new
                        {
                            status = "success",
                            ticket = tradeData.ticket?.ToString(),
                            symbol = tradeData.symbol?.ToString() ?? "",
                            mappedSymbol = unitySymbol,
                            volume = adjustedVolume,
                            response = responseBody,
                            retryAttempts = attempt,
                            timestamp = DateTime.UtcNow
                        });
                        return;
                    }
                    else
                    {
                        Console.WriteLine($"✗ API call failed (attempt {attempt}/{maxRetries}): {response.StatusCode} - {responseBody}");
                        
                        if (attempt < maxRetries)
                        {
                            await Task.Delay(retryDelay * attempt);
                        }
                        else
                        {
                            // Notify GUI of failure
                            await NotifyGUI(new
                            {
                                status = "failed",
                                ticket = tradeData.ticket?.ToString(),
                                symbol = tradeData.symbol?.ToString() ?? "",
                                mappedSymbol = unitySymbol,
                                volume = adjustedVolume,
                                error = $"API Error: {response.StatusCode} - {responseBody}",
                                retryAttempts = attempt,
                                timestamp = DateTime.UtcNow
                            });
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"✗ Exception on attempt {attempt}/{maxRetries}: {ex.Message}");
                    
                    if (attempt < maxRetries)
                    {
                        await Task.Delay(retryDelay * attempt);
                    }
                    else
                    {
                        // Notify GUI of failure
                        await NotifyGUI(new
                        {
                            status = "failed",
                            ticket = tradeData.ticket?.ToString(),
                            symbol = tradeData.symbol?.ToString() ?? "",
                            error = $"Exception: {ex.Message}",
                            retryAttempts = attempt,
                            timestamp = DateTime.UtcNow
                        });
                    }
                }
            }
        }

        static async Task HandleGUIClient(TcpClient client)
        {
            var stream = client.GetStream();
            var buffer = new byte[4096];

            try
            {
                while (client.Connected && _isRunning)
                {
                    int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                    if (bytesRead == 0)
                        break;
                    // GUI can send commands here if needed
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling GUI client: {ex.Message}");
            }
            finally
            {
                lock (_lockObject)
                {
                    _guiClients.Remove(client);
                }
                client.Close();
                Console.WriteLine("GUI client disconnected");
            }
        }

        static async Task NotifyGUI(dynamic statusUpdate)
        {
            try
            {
                string json = JsonConvert.SerializeObject(statusUpdate);
                json += "\n";
                byte[] data = Encoding.UTF8.GetBytes(json);

                List<TcpClient> clientsToRemove = new List<TcpClient>();

                lock (_lockObject)
                {
                    foreach (var client in _guiClients.ToList())
                    {
                        try
                        {
                            if (client.Connected)
                            {
                                var stream = client.GetStream();
                                stream.Write(data, 0, data.Length);
                            }
                            else
                            {
                                clientsToRemove.Add(client);
                            }
                        }
                        catch
                        {
                            clientsToRemove.Add(client);
                        }
                    }

                    foreach (var client in clientsToRemove)
                    {
                        _guiClients.Remove(client);
                    }
                }

                Console.WriteLine($"[GUI_NOTIFY] {json.Trim()}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error notifying GUI: {ex.Message}");
            }
        }
    }
}

