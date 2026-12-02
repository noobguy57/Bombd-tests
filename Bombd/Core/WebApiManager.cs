using System.Text;
using System.Text.Json;
using System.Xml;
using Bombd.Globals;
using Bombd.Helpers;
using Bombd.Logging;
using Bombd.Types.Network.Objects;
using Bombd.Types.Network.Races;

namespace Bombd.Core;

public class WebApiManager
{
    private static string? ContentUpdatesURL;
    
    private static string MakeRequest(string url)
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.Add("server_id", BombdServer.Instance.ClusterUuid);
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        try
        {
            var response = client.Send(request);
            if (!response.IsSuccessStatusCode) return string.Empty;
            
            using var reader = new StreamReader(response.Content.ReadAsStream());
            return reader.ReadToEnd();
        }
        catch (Exception)
        {
            Logger.LogError<WebApiManager>($"Request to {url} failed!");
            return string.Empty;
        }
    }
    
    public static EventSettings GetSingleEvent(string type)
    {
        List<EventSettings> settings = GetSeriesEvent(type);
        // Default EventSettings constructor is track studio.
        return settings.Count == 0 ? new EventSettings(Platform.ModNation) : settings[0];
    }
    
    public static List<EventSettings> GetSeriesEvent(string type)
    {
        var events = new List<EventSettings>();
        if (string.IsNullOrEmpty(ContentUpdatesURL)) return events;
        
        string xml =
            MakeRequest(
                $"{BombdConfig.Instance.ApiURL}/{ContentUpdatesURL}?platform=PS3&content_update_type={type}");
        if (string.IsNullOrEmpty(xml)) return events;

        try
        {
            var contentDocument = new XmlDocument();
            var eventDocument = new XmlDocument();
            contentDocument.LoadXml(xml);
            var tags = contentDocument.GetElementsByTagName("data");
            if (tags.Count == 0) return events;
            
            string data = Encoding.UTF8.GetString(Convert.FromBase64String(tags[0].InnerText));
            eventDocument.LoadXml(data);
            
            foreach (XmlElement evt in eventDocument.GetElementsByTagName("event"))
            {
                var attributes = evt.Attributes;
                events.Add(new EventSettings(Platform.ModNation)
                {
                    TrackName = attributes["name"].Value,
                    CreationId = int.Parse(attributes["id"].Value),
                    NumLaps = int.Parse(attributes["laps"].Value),
                });   
            }
        }
        catch (Exception)
        {
            Logger.LogError<WebApiManager>("An error occurred parsing content updates!");
        }
        
        return events;
    }

    public static List<EventSettings> GetTopTracks()
    {
        var events = GetSeriesEvent("THEMED_EVENTS");
        for (int i = 0; i < events.Count; ++i)
        {
            var settings = events[i];
            settings.CareerEventIndex = CoiInfo.SPHERE_INDEX_TOP_TRACKS;
            settings.SeriesEventIndex = i;
            settings.AiEnabled = false;
        }

        return events;
    }

    public static EventSettings GetHotSeat()
    {
        var settings = GetSingleEvent("HOT_SEAT_PLAYLIST");
        settings.CareerEventIndex = CoiInfo.SPHERE_INDEX_HOTSEAT;
        settings.RaceType = RaceType.HotSeat;
        return settings;
    }

    public static CoiInfo GetCircleOfInfluence()
    {
        var coi = new CoiInfo
        {
            Hotseat =
            {
                Event = GetHotSeat()
            },
            Themed =
            {
                Events = GetTopTracks()
            }
        };

        return coi;
    }

    public static List<int> GetRandomTracks(int currentTrackId, int playerCount)
    {
        string json = MakeRequest($"{BombdConfig.Instance.ApiURL}/api/VotePackage?trackId={currentTrackId}&playerCount={playerCount}");
        if (string.IsNullOrEmpty(json)) return Career.Karting.GetVotePackage(currentTrackId);
        
        try
        {
            var tracks = JsonSerializer.Deserialize<List<int>>(json);
            if (tracks != null)
                return tracks;
        }
        catch (Exception)
        {
            Logger.LogError<WebApiManager>("Failed to parse VotePackage from Web API");
        }
        
        return Career.Karting.GetVotePackage(currentTrackId);
    }
    
    public record RankedPoolTrack(int Id, string Name, int Laps);

    private static volatile List<RankedPoolTrack> _rankedPool = new();
    private static volatile bool _rankedPoolLoaded;
    private static DateTime _rankedPoolLastAttempt = DateTime.MinValue;
    private static int _rankedPoolRefreshing;

    public static List<RankedPoolTrack> GetRankedPool()
    {
        if (!_rankedPoolLoaded && DateTime.UtcNow - _rankedPoolLastAttempt > TimeSpan.FromMinutes(1))
            RefreshRankedPoolInBackground();

        return _rankedPool;
    }

    public static void RefreshRankedPoolInBackground()
    {
        if (Interlocked.Exchange(ref _rankedPoolRefreshing, 1) == 1) return;

        Task.Run(() =>
        {
            try { RefreshRankedPool(); }
            finally { Interlocked.Exchange(ref _rankedPoolRefreshing, 0); }
        });
    }

    private static void RefreshRankedPool()
    {
        _rankedPoolLastAttempt = DateTime.UtcNow;
        if (string.IsNullOrEmpty(ContentUpdatesURL)) return;

        string xml = MakeRequest(
            $"{BombdConfig.Instance.ApiURL}/{ContentUpdatesURL}?platform=PS3&content_update_type=RANKED_POOL");
        if (string.IsNullOrEmpty(xml)) return;   // Web API unreachable, try later

        try
        {
            var contentDocument = new XmlDocument();
            contentDocument.LoadXml(xml);
            var tags = contentDocument.GetElementsByTagName("data");
            if (tags.Count == 0) return;   // Web API without ranked pool support fallback case

            var eventDocument = new XmlDocument();
            eventDocument.LoadXml(Encoding.UTF8.GetString(Convert.FromBase64String(tags[0].InnerText)));

            var pool = new List<RankedPoolTrack>();
            foreach (XmlElement evt in eventDocument.GetElementsByTagName("event"))
                pool.Add(new RankedPoolTrack(
                    int.Parse(evt.GetAttribute("id")),
                    evt.GetAttribute("name"),
                    int.Parse(evt.GetAttribute("laps"))));

            _rankedPool = pool;
            _rankedPoolLoaded = true;
            Logger.LogInfo<WebApiManager>(pool.Count == 0
                ? "Ranked pool is empty, using the built-in tracks"
                : $"Ranked pool loaded: {pool.Count} tracks");
        }
        catch (Exception)
        {
            Logger.LogError<WebApiManager>("Failed to parse the ranked pool from content updates!");
        }
    }

    public static SeriesInfo GetTopTrackSeries(int owner, string kartParkHome)
    {
        var info = new SeriesInfo(Platform.ModNation);
        var events = GetTopTracks();
        foreach (var settings in events)
        {
            settings.OwnerNetcodeUserId = owner;
            settings.KartParkHome = kartParkHome;
            info.Events.Add(settings);
        }
        
        return info;
    }

    public static void Initialize()
    {
        if (string.IsNullOrEmpty(BombdConfig.Instance.ApiURL))
        {
            Logger.LogWarning<WebApiManager>("No Web API URL provided!");
            return;
        }
        
        // Strip the trailing slash from the URL if someone left it in
        string url = BombdConfig.Instance.ApiURL.TrimEnd('/');
        BombdConfig.Instance.ApiURL = url;
        
        string xml = MakeRequest($"{url}/resources/content_update.latest.xml");
        if (string.IsNullOrEmpty(xml))
        {
            Logger.LogWarning<WebApiManager>("Content updates XML was empty!");
            return;
        }
        
        try
        {
            var document = new XmlDocument();
            document.LoadXml(xml);

            var tags = document.GetElementsByTagName("request");
            if (tags.Count == 0)
            {
                Logger.LogWarning<WebApiManager>("No content updates URL in XML!");
                return;
            }
            
            ContentUpdatesURL = tags[0].Attributes["url"].Value;
            RefreshRankedPoolInBackground();
        }
        catch (Exception)
        {
            Logger.LogError<WebApiManager>("Failed to parse content updates XML!");
        }
    }
}