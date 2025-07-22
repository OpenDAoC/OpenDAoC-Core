using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using TauriDotNetBridge.Contracts;

namespace Sample.TauriPlugIn;

class RemoteManifest {
    public string newVersion { get; set; }
}
public class HomeController: IHostedService
{
    AppState state = null;
    IEventPublisher publisher = null;
    ServiceMediator mediator = null;
    NewsFeed newsFeed = null;

    public HomeController(IEventPublisher publisher, AppState state, ServiceMediator mediator, NewsFeed newsFeed)
    { 
        this.state = state;
        this.publisher = publisher;
        this.mediator = mediator;
        this.newsFeed = newsFeed;
    }
    public string Greet(string name) =>
        $"Hello, {name}! You've been greeted from C#!";
    public void UpdateExePath(string path) {
        state.ExePath = path;
    }
    
    public void websocketMessage(string message) {
        Console.WriteLine($"websocketMessage {message}");
        publisher.Publish("btwebsocketmessage", message);
    }
    public void injectCharSelect() {
        Console.WriteLine($"InjectCharSelect");
        CharSelectManager.Inject();
    }
    public async Task StartAsync(CancellationToken cancellationToken)
    {

    }
    Task downloadTask = null;

    bool registeredHotkeys = false;
    public void StartPatcher(string version) {
        
     
        using (WebClient client = new ()) {
            string str = client.DownloadString("https://blackthorn-daoc.com/api/patcher");
            Console.WriteLine(str);
            RemoteManifest json = JsonSerializer.Deserialize<RemoteManifest>(str);
            string remoteVersion = json.newVersion;
            Console.WriteLine($"remoteVerison {remoteVersion} v {version}");
            if (remoteVersion == version) {
                Console.WriteLine($"Already up to date");
                return;
            }
        }
        Console.WriteLine($"StartPatcher to {state.ExePath}\\update\\BlackthornLauncher.exe");
        FileDownloader downloader = new FileDownloader(); 
        publisher.Publish("update-progress", 0);
        downloadTask = downloader.DownloadFileAsync(
            "https://blackthorn.b-cdn.net/launcher/BlackthornLauncher.exe",
           // $"D:\\Projects\\C#\\BlackthornLauncherUpdater\\bin\\Debug\\net8.0\\BlackthornLauncher.exe",
            $"{state.ExePath}/update/BlackthornLauncher.exe",
            percent => {
                if (percent % 10 == 0) {
                    Console.WriteLine($"Downloaded: {percent}%");
                }              
                publisher.Publish("update-progress", percent);
            }
        );
        
    }
    public string RequestPlayerInfo(){
        Console.WriteLine($"PlayerInfo called");
        var playerInfo =   state.GetPlayerInfo().Result;
        Console.WriteLine($"PlayerInfo {playerInfo.level}");
        return $"PlayerInfo {playerInfo.level}";
    }
    public AppConfig AppConfig() {
        return state.Config;
    }
    
    public void inInput(string isInInput) {
        Console.WriteLine($"IsInInput called with: {isInInput}");
        if (newsFeed != null) {
            newsFeed.IsInInput = isInInput == "true";
        }
    }
    public void changeToGame(string data) {
        Console.WriteLine($"changeToGame called with: {data}");
        if (newsFeed == null){
            Console.WriteLine($"changeToGame NewsFeed is null");
            return;
        }
        NativeMethods.SetForegroundWindow(NewsFeed.daocHwnd);
        Console.WriteLine($"changeToGame set foreground window to {NewsFeed.daocHwnd}");
    }
}
