//+------------------------------------------------------------------+
//|                                          CopyTradeBridge.mq5     |
//|                        Copy Trading Bridge to Unity.Finance      |
//+------------------------------------------------------------------+
#property copyright "Copy Trading Bridge"
#property link      ""
#property version   "1.00"
#property strict

#include <Trade\Trade.mqh>
#include <Trade\PositionInfo.mqh>
#include <Trade\OrderInfo.mqh>

//--- Input parameters
input int      BridgePort = 8888;           // Bridge server port
input string   BridgeHost = "127.0.0.1";    // Bridge server host
input bool     EnableCopyTrading = true;   // Enable copy trading
input double   VolumeMultiplier = 1.0;      // Volume multiplier

//--- Global variables
CTrade         trade;
CPositionInfo  position;
COrderInfo     order;
int            socketHandle = INVALID_HANDLE;
datetime       lastConnectionAttempt = 0;
int            reconnectInterval = 5;       // seconds

//+------------------------------------------------------------------+
//| Expert initialization function                                   |
//+------------------------------------------------------------------+
int OnInit()
{
   Print("CopyTradeBridge EA initialized");
   
   if(!EnableCopyTrading)
   {
      Print("Copy trading is disabled");
      return(INIT_SUCCEEDED);
   }
   
   if(!ConnectToBridge())
   {
      Print("Failed to connect to bridge. Will retry...");
   }
   
   return(INIT_SUCCEEDED);
}

//+------------------------------------------------------------------+
//| Expert deinitialization function                                 |
//+------------------------------------------------------------------+
void OnDeinit(const int reason)
{
   DisconnectFromBridge();
   Print("CopyTradeBridge EA deinitialized");
}

//+------------------------------------------------------------------+
//| Expert tick function                                             |
//+------------------------------------------------------------------+
void OnTick()
{
   // Check connection and reconnect if needed
   if(socketHandle == INVALID_HANDLE)
   {
      datetime currentTime = TimeCurrent();
      if(currentTime - lastConnectionAttempt >= reconnectInterval)
      {
         ConnectToBridge();
         lastConnectionAttempt = currentTime;
      }
      return;
   }
   
   // Monitor for new positions
   CheckForNewPositions();
}

//+------------------------------------------------------------------+
//| Trade event handler                                              |
//+------------------------------------------------------------------+
void OnTrade()
{
   if(!EnableCopyTrading || socketHandle == INVALID_HANDLE)
      return;
   
   // Get the last deal
   if(HistorySelect(0, TimeCurrent()))
   {
      int totalDeals = HistoryDealsTotal();
      if(totalDeals > 0)
      {
         ulong ticket = HistoryDealGetTicket(totalDeals - 1);
         if(ticket > 0)
         {
            ProcessDeal(ticket);
         }
      }
   }
}

//+------------------------------------------------------------------+
//| Connect to bridge server                                         |
//+------------------------------------------------------------------+
bool ConnectToBridge()
{
   if(socketHandle != INVALID_HANDLE)
   {
      SocketClose(socketHandle);
   }
   
   socketHandle = SocketCreate();
   if(socketHandle == INVALID_HANDLE)
   {
      Print("Failed to create socket");
      return false;
   }
   
   if(!SocketConnect(socketHandle, BridgeHost, BridgePort, 1000))
   {
      Print("Failed to connect to bridge at ", BridgeHost, ":", BridgePort);
      SocketClose(socketHandle);
      socketHandle = INVALID_HANDLE;
      return false;
   }
   
   Print("Connected to bridge at ", BridgeHost, ":", BridgePort);
   return true;
}

//+------------------------------------------------------------------+
//| Disconnect from bridge server                                    |
//+------------------------------------------------------------------+
void DisconnectFromBridge()
{
   if(socketHandle != INVALID_HANDLE)
   {
      SocketClose(socketHandle);
      socketHandle = INVALID_HANDLE;
      Print("Disconnected from bridge");
   }
}

//+------------------------------------------------------------------+
//| Check for new positions                                          |
//+------------------------------------------------------------------+
void CheckForNewPositions()
{
   static int lastPositionsCount = 0;
   int currentPositionsCount = PositionsTotal();
   
   if(currentPositionsCount != lastPositionsCount)
   {
      // New position opened or closed
      for(int i = PositionsTotal() - 1; i >= 0; i--)
      {
         if(position.SelectByIndex(i))
         {
            SendPositionToBridge(position);
         }
      }
      lastPositionsCount = currentPositionsCount;
   }
}

//+------------------------------------------------------------------+
//| Process deal information                                         |
//+------------------------------------------------------------------+
void ProcessDeal(ulong ticket)
{
   long dealType = HistoryDealGetInteger(ticket, DEAL_TYPE);
   string symbol = HistoryDealGetString(ticket, DEAL_SYMBOL);
   double volume = HistoryDealGetDouble(ticket, DEAL_VOLUME);
   double price = HistoryDealGetDouble(ticket, DEAL_PRICE);
   long orderType = HistoryDealGetInteger(ticket, DEAL_ENTRY);
   datetime time = (datetime)HistoryDealGetInteger(ticket, DEAL_TIME);
   
   // Create JSON message
   string json = CreateTradeMessage(
      (long)ticket,
      symbol,
      dealType,
      volume,
      price,
      orderType,
      time
   );
   
   SendToBridge(json);
}

//+------------------------------------------------------------------+
//| Send position to bridge                                          |
//+------------------------------------------------------------------+
void SendPositionToBridge(CPositionInfo &pos)
{
   string json = CreatePositionMessage(
      (long)pos.Ticket(),
      pos.Symbol(),
      (long)pos.Type(),
      pos.Volume(),
      pos.PriceOpen(),
      pos.Time()
   );
   
   SendToBridge(json);
}

//+------------------------------------------------------------------+
//| Create trade message JSON                                        |
//+------------------------------------------------------------------+
string CreateTradeMessage(long ticket, string symbol, long dealType, 
                          double volume, double price, long orderType, datetime time)
{
   string orderTypeStr = "";
   if(orderType == DEAL_ENTRY_IN)
      orderTypeStr = "MARKET";
   else if(orderType == DEAL_ENTRY_OUT)
      orderTypeStr = "CLOSE";
   
   string dealTypeStr = "";
   if(dealType == DEAL_TYPE_BUY)
      dealTypeStr = "BUY";
   else if(dealType == DEAL_TYPE_SELL)
      dealTypeStr = "SELL";
   
   string json = StringFormat(
      "{\"type\":\"TRADE\",\"ticket\":%d,\"symbol\":\"%s\",\"orderType\":\"%s\",\"dealType\":\"%s\",\"volume\":%.2f,\"price\":%.5f,\"time\":%d}",
      ticket, symbol, orderTypeStr, dealTypeStr, volume, price, (long)time
   );
   
   return json;
}

//+------------------------------------------------------------------+
//| Create position message JSON                                     |
//+------------------------------------------------------------------+
string CreatePositionMessage(long ticket, string symbol, long posType, 
                            double volume, double price, datetime time)
{
   string posTypeStr = (posType == POSITION_TYPE_BUY) ? "BUY" : "SELL";
   
   string json = StringFormat(
      "{\"type\":\"POSITION\",\"ticket\":%d,\"symbol\":\"%s\",\"positionType\":\"%s\",\"volume\":%.2f,\"price\":%.5f,\"time\":%d}",
      ticket, symbol, posTypeStr, volume, price, (long)time
   );
   
   return json;
}

//+------------------------------------------------------------------+
//| Send message to bridge                                           |
//+------------------------------------------------------------------+
void SendToBridge(string message)
{
   if(socketHandle == INVALID_HANDLE)
   {
      if(!ConnectToBridge())
         return;
   }
   
   // Add newline delimiter
   message += "\n";
   
   uchar data[];
   int len = StringToCharArray(message, data, 0, StringLen(message));
   
   int sent = SocketSend(socketHandle, data, len);
   if(sent <= 0)
   {
      Print("Failed to send message to bridge. Error: ", GetLastError());
      DisconnectFromBridge();
   }
   else
   {
      Print("Sent to bridge: ", message);
   }
}
//+------------------------------------------------------------------+

