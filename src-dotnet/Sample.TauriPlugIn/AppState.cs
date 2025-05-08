namespace Sample.TauriPlugIn;

using TauriDotNetBridge.Contracts;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;

/*
Call the api to get data
Set AppState.PlayerInfo = data



*/



public class AppState: IHostedService
{

    public HttpClient httpClient;
    private AppConfig config = null;
    IEventPublisher publisher = null;
    public static string BASE_IP = "168.119.89.228";

    public string ExePath {
        get;
        set;
    }
    public AppState(IEventPublisher publisher)
    {
        this.publisher = publisher;
        httpClient = new HttpClient();
        httpClient.DefaultRequestHeaders.Add("BT", "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3NDYxMzM2MTksImFjY291bnQiOiJnZXNoIiwidmVyc2lvbiI6IjAuNS4yIn0.D0yZDPqnJ3gKzQv3OJh3oScCSKy8Kn9k9t566gskwC8JVN8Zeh0xsiqi69purIoVPeLtXmr9pLrukOUuNb1ODK5D8RHoaKMVjPLIlZS0ga-6r657o8m_AJPCgD8NfoXG-iQqG_kO5esIymoaB_-E9GyrZC9dU31onlQWljj-dvycGAsUdI0vCqIBhzsxNXnBpTMqB_yIPNZHsCJpW1H6zCZ8f71cpN_BTtnOVBIB1Tvpn3AFdPF3aG8cBDGNfpvfXVU23sJbMYHPdhGTAiLVUNGZm59vVVHYxXNKIbx_oXDMZzPZd8jnqxQXYoOn9LfK4MhRhNjJ-fY4EcJ2XLtzUA");
        // client.BaseAddress = new Uri("http://127.0.0.1:5000");
        httpClient.BaseAddress = new Uri($"http://{BASE_IP}:5000");

        string filePath = "config.json";

        if (File.Exists(filePath))
        {
            try
            {
                string jsonContent = File.ReadAllText(filePath);
                Console.WriteLine($"Config file content: {jsonContent}");
        string currentDirectory = Directory.GetCurrentDirectory();
        Console.WriteLine($"Currentl    y running in directory: {currentDirectory}");
                config = JsonSerializer.Deserialize<AppConfig>(jsonContent);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error reading config: {ex.Message}");
            }
        } else {
            Console.WriteLine($"Config does not exist");
        }
    }
    public int Level {
        get;
        set;
    } = 1; 

    public PlayerInfo PlayerInfo {
        get;
        set;
    }
    public AppConfig Config {
        get {
            return config;
        }
    }
    
    public async Task StartAsync(CancellationToken cancellationToken)
    {

    }

    public async Task<PlayerInfo> GetPlayerInfo()
    {  
        Console.WriteLine($"Getting playerinfo dsssf"); 
        PlayerInfo = await httpClient.GetFromJsonAsync<PlayerInfo>("player-info");
 
        Console.WriteLine($"Got playerinfo {PlayerInfo.level}");
        publisher.Publish("playerinfo", PlayerInfo);
        return PlayerInfo;
    }

}
public enum eCraftingSkill : int
{
    NoCrafting = 0,
    WeaponCrafting = 1,
    ArmorCrafting = 2,
    SiegeCrafting = 3,
    Alchemy = 4,
    MetalWorking = 6,
    LeatherCrafting = 7,
    ClothWorking = 8,
    GemCutting = 9,
    HerbalCrafting = 10,
    Tailoring = 11,
    Fletching = 12,
    SpellCrafting = 13,
    WoodWorking = 14,
    BasicCrafting = 15,
    _Last = 15,
}
public class PlayerInfo
{
    public int level { get; set; }
    public int realm { get; set; }

    public eCraftingSkill craftSkillType {  get; set; }
    public string craftSkill { get; set; }
    public int craftSkillValue { get; set; }
    public Dictionary<eCraftingSkill, int> craftSkills { get; set; }
    public string error { get; set; }
    public ushort zoneId
    {
        get;
        set;
    }
}