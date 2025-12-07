// Mock Unity.Finance API Server for Testing
// This allows you to demonstrate the bridge works before getting real API credentials
// Run this alongside your bridge to show end-to-end functionality

using System;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace MockUnityFinanceAPI
{
    class MockAPIServer
    {
        private static HttpListener? _listener;
        private static bool _isRunning = true;
        private static int _port = 8080;

        static async Task Main(string[] args)
        {
            Console.WriteLine("Mock Unity.Finance API Server");
            Console.WriteLine("==============================");
            Console.WriteLine($"Listening on http://localhost:{_port}/api/v1/orders");
            Console.WriteLine("Press Ctrl+C to stop\n");

            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://localhost:{_port}/api/v1/orders/");
            _listener.Start();

            // Handle requests
            while (_isRunning)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequest(context));
                }
                catch (Exception ex)
                {
                    if (_isRunning)
                        Console.WriteLine($"Error: {ex.Message}");
                }
            }
        }

        static async Task HandleRequest(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;

            try
            {
                // Read request body
                string requestBody = "";
                if (request.HasEntityBody)
                {
                    using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
                    requestBody = await reader.ReadToEndAsync();
                }

                Console.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Received Request:");
                Console.WriteLine($"  Method: {request.HttpMethod}");
                Console.WriteLine($"  URL: {request.Url}");
                Console.WriteLine($"  Body: {requestBody}");
                Console.WriteLine();

                // Parse request
                dynamic? orderRequest = null;
                if (!string.IsNullOrEmpty(requestBody))
                {
                    try
                    {
                        orderRequest = JsonConvert.DeserializeObject<dynamic>(requestBody);
                    }
                    catch
                    {
                        // Invalid JSON
                    }
                }

                // Simulate API processing delay (50-200ms)
                await Task.Delay(new Random().Next(50, 200));

                // Simulate success (90% success rate) or failure (10% failure rate)
                bool shouldSucceed = new Random().Next(1, 101) > 10;

                if (shouldSucceed)
                {
                    // Success response
                    var successResponse = new
                    {
                        status = "success",
                        orderId = $"UNITY_{DateTime.Now.Ticks}",
                        symbol = orderRequest?.symbol?.ToString() ?? "UNKNOWN",
                        side = orderRequest?.side?.ToString() ?? "UNKNOWN",
                        quantity = orderRequest?.quantity?.ToString() ?? "0",
                        executedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                        message = "Order executed successfully"
                    };

                    string responseJson = JsonConvert.SerializeObject(successResponse, Formatting.Indented);
                    byte[] buffer = Encoding.UTF8.GetBytes(responseJson);

                    response.ContentType = "application/json";
                    response.StatusCode = 200;
                    response.ContentLength64 = buffer.Length;
                    await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);

                    Console.WriteLine($"  ✓ Response: 200 OK");
                    Console.WriteLine($"  Response: {responseJson}\n");
                }
                else
                {
                    // Simulate various error scenarios
                    int errorType = new Random().Next(1, 4);
                    int statusCode = 400;
                    string errorMessage = "";

                    switch (errorType)
                    {
                        case 1:
                            statusCode = 400;
                            errorMessage = "Invalid symbol";
                            break;
                        case 2:
                            statusCode = 401;
                            errorMessage = "Unauthorized - Invalid API key";
                            break;
                        case 3:
                            statusCode = 500;
                            errorMessage = "Internal server error";
                            break;
                    }

                    var errorResponse = new
                    {
                        status = "error",
                        errorCode = statusCode,
                        message = errorMessage,
                        timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ")
                    };

                    string responseJson = JsonConvert.SerializeObject(errorResponse, Formatting.Indented);
                    byte[] buffer = Encoding.UTF8.GetBytes(responseJson);

                    response.ContentType = "application/json";
                    response.StatusCode = statusCode;
                    response.ContentLength64 = buffer.Length;
                    await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);

                    Console.WriteLine($"  ✗ Response: {statusCode} {errorMessage}");
                    Console.WriteLine($"  Response: {responseJson}\n");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ✗ Error processing request: {ex.Message}\n");
                response.StatusCode = 500;
            }
            finally
            {
                response.Close();
            }
        }
    }
}

