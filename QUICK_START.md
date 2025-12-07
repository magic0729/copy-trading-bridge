# Quick Start Guide

Get the copy-trading bridge up and running in 5 minutes.

## Prerequisites Check

- [ ] .NET 6.0 SDK installed
- [ ] MetaTrader 4/5 installed
- [ ] Unity.Finance API credentials ready

## Step 1: Configure Bridge (2 minutes)

1. Open `Bridge/Program.cs`
2. Update these lines:
   ```csharp
   private static string _unityApiUrl = "https://api.unity.finance"; // Your API URL
   private static string _apiKey = "YOUR_API_KEY"; // Your API key
   ```
3. Save the file

## Step 2: Build Applications (1 minute)

```bash
# Build Bridge
cd Bridge
dotnet build

# Build GUI
cd ../GUI
dotnet build
```

## Step 3: Install Expert Advisor (1 minute)

1. In MT4/5: `File` → `Open Data Folder`
2. Navigate to `MQL5/Experts` (or `MQL4/Experts` for MT4)
3. Copy `MT4_EA/CopyTradeBridge.mq5` to this folder
4. Open MetaEditor (F4 in MT4/5)
5. Open `CopyTradeBridge.mq5` and press F7 to compile

## Step 4: Run the System (1 minute)

**Terminal 1 - Start Bridge:**
```bash
cd Bridge
dotnet run
```

**Terminal 2 - Start GUI:**
```bash
cd GUI
dotnet run
```
- Login with any username/password

**MT4/5:**
- Drag `CopyTradeBridge` EA to a chart
- Set BridgeHost: `127.0.0.1`, BridgePort: `8888`
- Enable AutoTrading

## Step 5: Test (30 seconds)

1. Place a market order in MT4/5 (e.g., EURUSD Buy 0.01)
2. Check GUI "Trades" tab - should see the trade appear
3. Check bridge console - should show API call

## Troubleshooting

**EA not connecting?**
- Check bridge is running
- Verify port 8888 is not blocked by firewall

**GUI not showing trades?**
- Check status bar shows "Connected to Bridge"
- Verify EA is attached and AutoTrading is enabled

**API calls failing?**
- Verify API URL and key in `Bridge/Program.cs`
- Check network connectivity

## Next Steps

- Read `README.md` for detailed documentation
- See `TESTING_GUIDE.md` for comprehensive testing scenarios
- Customize symbol mappings and volume ratios in `Bridge/Program.cs`

