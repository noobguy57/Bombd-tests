using System.Xml.Serialization;
using Bombd.Helpers;
using Bombd.Types.Network.Objects;
using Bombd.Types.Network.Races;
using Bombd.Core;
using Bombd.Logging;

namespace Bombd.Types.Story;

[XmlRoot("CareerData")]
public class CareerData
{
    private static readonly XmlSerializer CareerSerializer = new(typeof(CareerData));

    public Platform Platform;
    public List<CareerTrack> Tracks = new();
    public List<AiDefinition> AiDefinitions = new();
    [XmlIgnore] public List<CareerTrack> VotableTracks = new();

    public static CareerData Load(string file)
    {
        string data = File.ReadAllText(file);
        using var reader = new StringReader(data);
        var career = (CareerData) CareerSerializer.Deserialize(reader)!;
        career.VotableTracks = career.Tracks.Where(track => track.Votable).ToList();
        return career;
    }

    private List<EventSettings> GetPoolEvents()
    {
        var events = new List<EventSettings>();
        if (Platform != Platform.ModNation) return events;

        foreach (var entry in WebApiManager.GetRankedPool())
        {
            CareerTrack? builtIn = Tracks.FirstOrDefault(track => track.Id == entry.Id);
            if (builtIn != null)
                events.Add(new EventSettings(Platform, builtIn));
            else if (entry.Id >= 10000 && !string.IsNullOrEmpty(entry.Name))
                events.Add(new EventSettings(Platform)
                {
                    TrackName = entry.Name,
                    CreationId = entry.Id,
                    NumLaps = entry.Laps > 0 ? entry.Laps : 3
                });
            else
                Logger.LogWarning<CareerData>($"Ranked pool track {entry.Id} isn't a known track, skipping it");
        }

        return events;
    }

    private List<EventSettings> GetBuiltInEvents() 
    {
        return Tracks.Select(track => new EventSettings(Platform, track)).ToList();
    }

    private List<EventSettings> GetRankedCandidates()
    {
        var pool = GetPoolEvents();
        return pool.Count > 0 ? pool : GetBuiltInEvents();
    }

    private static void MakeRanked(EventSettings settings, int owner)
    {
        settings.AiEnabled = false;
        settings.OwnerNetcodeUserId = owner;
        settings.KartSpeed = SpeedClass.Fastest;
        settings.IsRanked = true;
    }

    public EventSettings GetRankedEvent(int owner, int previousTrackId = -1)
    {
        var candidates = GetRankedCandidates();

        var choices = candidates.Where(settings => settings.CreationId != previousTrackId).ToList();
        if (choices.Count == 0)
            choices = candidates;

        var chosen = choices[Random.Shared.Next(choices.Count)];
        MakeRanked(chosen, owner);
        return chosen;
    }

    public SeriesInfo GetRankedSeries(int count, int owner)
    {
        var info = new SeriesInfo(Platform);

        var events = GetRankedCandidates()
            .OrderBy(_ => Random.Shared.Next())
            .Take(count)
            .ToList();

        if (events.Count < count)
        {
            var used = events.Select(settings => settings.CreationId).ToHashSet();
            events.AddRange(GetBuiltInEvents()
                .Where(settings => !used.Contains(settings.CreationId))
                .OrderBy(_ => Random.Shared.Next())
                .Take(count - events.Count));
        }

        foreach (var settings in events.OrderBy(_ => Random.Shared.Next()))
        {
            settings.SeriesEventIndex = info.Events.Count;
            MakeRanked(settings, owner);
            info.Events.Add(settings);
        }

        return info;
    }

    public List<int> GetVotePackage(int previousTrackId)
    {
        HashSet<int> selected =
        [
            previousTrackId
        ];
        List<int> tracks = new(3);
        
        var random = new Random();
        while (tracks.Count != 3)
        {
            int trackId = VotableTracks[random.Next(0, VotableTracks.Count)].Id;
            if (selected.Contains(trackId)) continue;
            tracks.Add(trackId);
            selected.Add(trackId);
        }

        return tracks;
    }

    public List<AiDefinition> GetRandomAi(int count)
    {
        List<AiDefinition> definitions = new();
        HashSet<int> selected = new();

        var random = new Random();
        while (definitions.Count != count)
        {
            int index = random.Next(0, AiDefinitions.Count);
            if (selected.Contains(index)) continue;
            definitions.Add(AiDefinitions[index]);
            selected.Add(index);
        }

        return definitions;
    }
}