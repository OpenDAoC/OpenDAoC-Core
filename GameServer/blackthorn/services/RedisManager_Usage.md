# RedisManager Usage Guide

The RedisManager provides a simple interface for managing Redis lists with optional trimming functionality.

## Configuration

The RedisManager uses environment variables for configuration:

- `REDIS_HOST` - Redis server hostname (default: localhost)
- `REDIS_PORT` - Redis server port (default: 6379)
- `REDIS_PASSWORD` - Redis password (optional)
- `REDIS_DATABASE` - Redis database number (default: 0)

## Basic Usage

### Adding Items to a List

```csharp
// Add a single item to a list
var length = RedisManager.AddToList("player_actions", "player_login:john_doe");

// Add with auto-trimming to keep only the last 100 items
var length = RedisManager.AddToList("recent_events", "event_data", maxLength: 100);

// Async version
var length = await RedisManager.AddToListAsync("activity_log", "user_activity", maxLength: 50);

// Add multiple items
var items = new[] { "item1", "item2", "item3" };
var length = await RedisManager.AddToListAsync("batch_data", items, maxLength: 200);
```

### Getting Items from a List

```csharp
// Get all items from a list (newest first)
var items = RedisManager.GetList("player_actions");

// Async version
var items = await RedisManager.GetListAsync("recent_events");

// Get a specific range (first 10 items)
var recentItems = await RedisManager.GetListRangeAsync("activity_log", 0, 9);

// Get list length
var count = RedisManager.GetListLength("player_actions");
var count = await RedisManager.GetListLengthAsync("player_actions");
```

### List Management

```csharp
// Check if a list exists
var exists = await RedisManager.ListExistsAsync("player_data");

// Trim a list manually
await RedisManager.TrimListAsync("old_data", 0, 49); // Keep only first 50 items

// Delete a list
var deleted = await RedisManager.DeleteListAsync("temporary_data");

// Check connection status
var isConnected = RedisManager.IsConnected;
```

## Common Use Cases

### Player Activity Logging

```csharp
public class PlayerActivityLogger
{
    private const int MAX_ACTIVITIES = 100;
    
    public static void LogPlayerAction(string playerName, string action)
    {
        var key = $"player_activity:{playerName}";
        var logEntry = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} - {action}";
        
        RedisManager.AddToList(key, logEntry, MAX_ACTIVITIES);
    }
    
    public static List<string> GetPlayerActivity(string playerName)
    {
        var key = $"player_activity:{playerName}";
        return RedisManager.GetList(key);
    }
}
```

### Recent Events Tracking

```csharp
public class EventTracker
{
    private const string EVENTS_KEY = "server_events";
    private const int MAX_EVENTS = 500;
    
    public static async Task LogEventAsync(string eventType, string details)
    {
        var eventData = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}|{eventType}|{details}";
        await RedisManager.AddToListAsync(EVENTS_KEY, eventData, MAX_EVENTS);
    }
    
    public static async Task<List<string>> GetRecentEventsAsync(int count = 50)
    {
        return await RedisManager.GetListRangeAsync(EVENTS_KEY, 0, count - 1);
    }
}
```

### Chat History

```csharp
public class ChatHistory
{
    private const int MAX_MESSAGES = 1000;
    
    public static void AddMessage(string channel, string message)
    {
        var key = $"chat:{channel}";
        var timestampedMessage = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} - {message}";
        
        RedisManager.AddToList(key, timestampedMessage, MAX_MESSAGES);
    }
    
    public static List<string> GetChannelHistory(string channel, int count = 100)
    {
        var key = $"chat:{channel}";
        return RedisManager.GetListRange(key, 0, count - 1).Result;
    }
}
```

## Error Handling

The RedisManager will throw exceptions if:
- Redis connection fails
- Invalid parameters are provided
- Redis operations fail

Wrap calls in try-catch blocks for production use:

```csharp
try
{
    var length = RedisManager.AddToList("my_list", "my_value");
    Console.WriteLine($"Added item, new length: {length}");
}
catch (Exception ex)
{
    log.Error("Failed to add item to Redis list", ex);
}
```

## Performance Notes

- Use async methods for better performance in high-throughput scenarios
- The trimming feature helps prevent memory issues by automatically maintaining list sizes
- Items are added to the beginning of lists (LPUSH), so the most recent items appear first
- Connection pooling is handled automatically by StackExchange.Redis 