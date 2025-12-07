using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json;

namespace CopyTradeGUI
{
    public partial class MainForm : Form
    {
        private DataGridView dgvTrades;
        private TextBox txtLogs;
        private Button btnSettings;
        private Button btnRefresh;
        private TabControl tabControl;
        private TabPage tabTrades;
        private TabPage tabSettings;
        private TabPage tabLogs;
        private DataGridView dgvSymbolMappings;
        private Label lblStatus;
        private System.Windows.Forms.Timer logMonitorTimer;
        private string logFilePath = "bridge_logs.txt";
        private TcpClient? bridgeClient;
        private NetworkStream? bridgeStream;
        private Task? bridgeListenerTask;
        private CancellationTokenSource? cancellationTokenSource;

        private List<TradeStatus> tradeStatuses = new List<TradeStatus>();

        public MainForm()
        {
            InitializeComponent();
            InitializeTradeGrid();
            InitializeSettingsGrid();
            ConnectToBridge();
            StartLogMonitoring();
        }

        private void InitializeComponent()
        {
            this.Text = "Copy Trading Bridge - Dashboard";
            this.Size = new Size(1000, 700);
            this.StartPosition = FormStartPosition.CenterScreen;

            // Tab Control
            this.tabControl = new TabControl();
            this.tabControl.Dock = DockStyle.Fill;
            this.tabControl.TabPages.Add("Trades");
            this.tabControl.TabPages.Add("Settings");
            this.tabControl.TabPages.Add("Logs");
            this.tabTrades = this.tabControl.TabPages[0];
            this.tabSettings = this.tabControl.TabPages[1];
            this.tabLogs = this.tabControl.TabPages[2];

            // Status Label
            this.lblStatus = new Label();
            this.lblStatus.Text = "Status: Monitoring...";
            this.lblStatus.Dock = DockStyle.Bottom;
            this.lblStatus.Height = 25;
            this.lblStatus.BackColor = Color.LightGreen;
            this.lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            this.lblStatus.Padding = new Padding(10, 0, 0, 0);

            // Trades Tab
            this.dgvTrades = new DataGridView();
            this.dgvTrades.Dock = DockStyle.Fill;
            this.dgvTrades.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            this.dgvTrades.ReadOnly = true;
            this.dgvTrades.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            this.dgvTrades.AllowUserToAddRows = false;
            this.tabTrades.Controls.Add(this.dgvTrades);

            // Settings Tab
            this.dgvSymbolMappings = new DataGridView();
            this.dgvSymbolMappings.Dock = DockStyle.Fill;
            this.dgvSymbolMappings.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            this.dgvSymbolMappings.ReadOnly = true;
            this.dgvSymbolMappings.AllowUserToAddRows = false;
            this.tabSettings.Controls.Add(this.dgvSymbolMappings);

            // Logs Tab
            this.txtLogs = new TextBox();
            this.txtLogs.Dock = DockStyle.Fill;
            this.txtLogs.Multiline = true;
            this.txtLogs.ScrollBars = ScrollBars.Vertical;
            this.txtLogs.ReadOnly = true;
            this.txtLogs.Font = new Font("Consolas", 9);
            this.tabLogs.Controls.Add(this.txtLogs);

            // Buttons
            this.btnRefresh = new Button();
            this.btnRefresh.Text = "Refresh";
            this.btnRefresh.Location = new Point(10, 10);
            this.btnRefresh.Size = new Size(100, 30);
            this.btnRefresh.Click += BtnRefresh_Click;
            this.tabTrades.Controls.Add(this.btnRefresh);

            this.Controls.Add(this.tabControl);
            this.Controls.Add(this.lblStatus);
        }

        private void InitializeTradeGrid()
        {
            dgvTrades.Columns.Clear();
            dgvTrades.Columns.Add("Ticket", "Order ID");
            dgvTrades.Columns.Add("Symbol", "Symbol");
            dgvTrades.Columns.Add("MappedSymbol", "Mapped Symbol");
            dgvTrades.Columns.Add("Volume", "Volume");
            dgvTrades.Columns.Add("Status", "Status");
            dgvTrades.Columns.Add("RetryAttempts", "Retry Attempts");
            dgvTrades.Columns.Add("Timestamp", "Timestamp");
            dgvTrades.Columns.Add("Error", "Error Message");

            // Format columns
            dgvTrades.Columns["Volume"].DefaultCellStyle.Format = "F2";
            dgvTrades.Columns["Timestamp"].DefaultCellStyle.Format = "yyyy-MM-dd HH:mm:ss";
            dgvTrades.Columns["Error"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        }

        private void InitializeSettingsGrid()
        {
            dgvSymbolMappings.Columns.Clear();
            dgvSymbolMappings.Columns.Add("MT4Symbol", "MT4/5 Symbol");
            dgvSymbolMappings.Columns.Add("UnitySymbol", "Unity.Finance Symbol");
            dgvSymbolMappings.Columns.Add("VolumeRatio", "Volume Ratio");

            // Add sample mappings (hardcoded for prototype)
            dgvSymbolMappings.Rows.Add("EURUSD", "EURUSD", "1.0");
            dgvSymbolMappings.Rows.Add("GBPUSD", "GBPUSD", "1.0");
            dgvSymbolMappings.Rows.Add("USDJPY", "USDJPY", "1.0");
            dgvSymbolMappings.Rows.Add("AUDUSD", "AUDUSD", "1.0");
            dgvSymbolMappings.Rows.Add("USDCAD", "USDCAD", "1.0");

            dgvSymbolMappings.Columns["VolumeRatio"].DefaultCellStyle.Format = "F2";
        }

        private void ConnectToBridge()
        {
            try
            {
                cancellationTokenSource = new CancellationTokenSource();
                bridgeClient = new TcpClient();
                bridgeClient.Connect("127.0.0.1", 8889); // GUI port
                bridgeStream = bridgeClient.GetStream();
                
                AddLog("Connected to bridge server");
                lblStatus.Text = "Status: Connected to Bridge";
                lblStatus.BackColor = Color.LightGreen;

                // Start listening for updates
                bridgeListenerTask = Task.Run(() => ListenToBridge(cancellationTokenSource.Token));
            }
            catch (Exception ex)
            {
                AddLog($"Failed to connect to bridge: {ex.Message}");
                lblStatus.Text = "Status: Disconnected";
                lblStatus.BackColor = Color.LightCoral;
            }
        }

        private async Task ListenToBridge(CancellationToken cancellationToken)
        {
            var buffer = new byte[4096];
            var messageBuilder = new StringBuilder();

            try
            {
                while (!cancellationToken.IsCancellationRequested && bridgeClient?.Connected == true)
                {
                    int bytesRead = await bridgeStream!.ReadAsync(buffer, 0, buffer.Length, cancellationToken);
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
                            ProcessBridgeMessage(message);
                        }
                        content = content.Substring(newlineIndex + 1);
                    }
                    messageBuilder.Clear();
                    messageBuilder.Append(content);
                }
            }
            catch (Exception ex)
            {
                if (InvokeRequired)
                {
                    Invoke(new Action(() => AddLog($"Bridge connection error: {ex.Message}")));
                }
            }
        }

        private void ProcessBridgeMessage(string jsonMessage)
        {
            try
            {
                var statusUpdate = JsonConvert.DeserializeObject<dynamic>(jsonMessage);
                if (statusUpdate == null)
                    return;

                var tradeStatus = new TradeStatus
                {
                    Ticket = statusUpdate.ticket?.ToString() ?? "",
                    Symbol = statusUpdate.symbol?.ToString() ?? "",
                    MappedSymbol = statusUpdate.mappedSymbol?.ToString() ?? statusUpdate.symbol?.ToString() ?? "",
                    Volume = statusUpdate.volume != null ? Convert.ToDouble(statusUpdate.volume.ToString()) : 0,
                    Status = statusUpdate.status?.ToString() ?? "",
                    RetryAttempts = statusUpdate.retryAttempts != null ? Convert.ToInt32(statusUpdate.retryAttempts.ToString()) : 0,
                    Timestamp = statusUpdate.timestamp != null ? 
                        DateTime.Parse(statusUpdate.timestamp.ToString()) : DateTime.UtcNow,
                    Error = statusUpdate.error?.ToString() ?? ""
                };

                AddTradeStatus(tradeStatus);
                AddLog($"Trade update: {tradeStatus.Ticket} - {tradeStatus.Status}");
            }
            catch (Exception ex)
            {
                AddLog($"Error processing bridge message: {ex.Message}");
            }
        }

        private void StartLogMonitoring()
        {
            // Additional log monitoring if needed
            logMonitorTimer = new System.Windows.Forms.Timer();
            logMonitorTimer.Interval = 5000; // Check every 5 seconds
            logMonitorTimer.Tick += LogMonitorTimer_Tick;
            logMonitorTimer.Start();
        }

        private void LogMonitorTimer_Tick(object sender, EventArgs e)
        {
            // Check bridge connection status
            if (bridgeClient == null || !bridgeClient.Connected)
            {
                lblStatus.Text = "Status: Disconnected - Attempting to reconnect...";
                lblStatus.BackColor = Color.Orange;
                
                // Attempt reconnection
                try
                {
                    ConnectToBridge();
                }
                catch
                {
                    // Will retry on next tick
                }
            }
        }

        public void AddTradeStatus(TradeStatus status)
        {
            if (InvokeRequired)
            {
                Invoke(new Action<TradeStatus>(AddTradeStatus), status);
                return;
            }

            tradeStatuses.Add(status);
            RefreshTradeGrid();
        }

        public void AddLog(string message)
        {
            if (InvokeRequired)
            {
                Invoke(new Action<string>(AddLog), message);
                return;
            }

            txtLogs.AppendText($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\r\n");
            txtLogs.SelectionStart = txtLogs.Text.Length;
            txtLogs.ScrollToCaret();
        }

        private void RefreshTradeGrid()
        {
            dgvTrades.Rows.Clear();
            foreach (var status in tradeStatuses.OrderByDescending(t => t.Timestamp))
            {
                int rowIndex = dgvTrades.Rows.Add(
                    status.Ticket,
                    status.Symbol,
                    status.MappedSymbol,
                    status.Volume,
                    status.Status,
                    status.RetryAttempts,
                    status.Timestamp,
                    status.Error
                );

                // Color code rows based on status
                if (status.Status == "success")
                {
                    dgvTrades.Rows[rowIndex].DefaultCellStyle.BackColor = Color.LightGreen;
                }
                else if (status.Status == "failed")
                {
                    dgvTrades.Rows[rowIndex].DefaultCellStyle.BackColor = Color.LightCoral;
                }
            }
        }

        private void BtnRefresh_Click(object sender, EventArgs e)
        {
            RefreshTradeGrid();
            AddLog("Trade list refreshed");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            logMonitorTimer?.Stop();
            cancellationTokenSource?.Cancel();
            bridgeStream?.Close();
            bridgeClient?.Close();
            base.OnFormClosing(e);
        }
    }

    public class TradeStatus
    {
        public string Ticket { get; set; } = "";
        public string Symbol { get; set; } = "";
        public string MappedSymbol { get; set; } = "";
        public double Volume { get; set; }
        public string Status { get; set; } = ""; // success, failed, pending
        public int RetryAttempts { get; set; }
        public DateTime Timestamp { get; set; }
        public string Error { get; set; } = "";
    }
}

