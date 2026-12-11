using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// The parts of BrimDeck's data that can be kept in a folder of their own (About › 数据存储). Each keeps its usual names in
// that folder (Names), so a part that follows the data folder and one kept elsewhere hold the same files.
public enum DataPart { Agenda, Shelf, Notices, Updates, Themes, Backups }

// A file BrimDeck could not delete from where the data used to be, and why (DataMove.Reason).
public sealed record DataLeftoverFile(string Path, string Reason);

// What a move left behind: the folder it moved from and the files still there.
public sealed record DataLeftover(string Folder, IReadOnlyList<DataLeftoverFile> Files);

// Where the data is: the data folder (null: the default one) and the parts kept elsewhere. Every folder is one BrimDeck made
// for itself, named BrimDeck, inside the folder the user chose, so removing it never touches the user's own files.
public sealed record DataPlaces
{
    public string? Root { get; init; }
    public IReadOnlyDictionary<DataPart, string> Parts { get; init; } = new Dictionary<DataPart, string>();
    public DataLeftover? Leftover { get; init; }

    public static DataPlaces Defaults { get; } = new();
    public DataPlaces WithPart(DataPart part, string? folder)
    {
        var parts = new Dictionary<DataPart, string>(Parts);
        if (folder is null) parts.Remove(part); else parts[part] = folder;
        return this with { Parts = parts };
    }
}

// The data folder of this Windows user. By default %LOCALAPPDATA%\BrimDeck; the user may move it, and parts of it, elsewhere.
// The default folder always keeps data-location.json, which says where everything is, so it is read before anything else, and
// the ledger of the Windows banners earlier versions turned off (the uninstaller reads it there).
public static class DataHome
{
    public const string FolderName = "BrimDeck", PlaceFile = "data-location.json";
    // The request a move is started with and what it came to (DataMover), both kept in the default folder.
    public const string MoveRequestFile = "data-move.json", MoveResultFile = "data-move-result.json";

    public static string Default { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
    public static DataPlaces Places { get; private set; } = DataPlaces.Defaults;
    public static string Root => Places.Root ?? Default;
    public static bool Moved => Places.Root is not null;

    // The folder a part's files are in.
    public static string Folder(DataPart part) => Places.Parts.TryGetValue(part, out var folder) ? folder : Root;
    public static bool KeptApart(DataPart part) => Places.Parts.ContainsKey(part);

    // The names a part keeps in its folder.
    public static IReadOnlyList<string> Names(DataPart part) => part switch
    {
        DataPart.Agenda => ["agenda"],
        DataPart.Shelf => ["shelf.dat", "shelf"],
        DataPart.Notices => ["notices"],
        DataPart.Updates => ["updates"],
        DataPart.Themes => ["themes"],
        _ => ["backups"],
    };

    // What never leaves the default folder.
    public static readonly IReadOnlySet<string> StaysHome = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { PlaceFile, PlaceFile + ".tmp", MoveRequestFile, MoveResultFile, "notice-banners.json", "notice-banners.json.bak" };

    // Tests point the default folder elsewhere.
    public static void UseDefault(string folder) { Default = folder; Places = DataPlaces.Defaults; }

    public static string PlacePath => Path.Combine(Default, PlaceFile);

    // Reads where the data is. A file that cannot be read leaves everything in the default folder, as before any move.
    public static DataPlaces Load()
    {
        Places = Read(PlacePath);
        return Places;
    }

    public static DataPlaces Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return DataPlaces.Defaults;
            var file = JsonSerializer.Deserialize<PlaceFileData>(File.ReadAllText(path), Json);
            if (file is null) return DataPlaces.Defaults;
            var parts = new Dictionary<DataPart, string>();
            foreach (var (name, folder) in file.Parts ?? [])
                if (Enum.TryParse<DataPart>(name, true, out var part) && Usable(folder)) parts[part] = folder;
            DataLeftover? leftover = file.Leftover is { Folder: { Length: > 0 } from, Files: { Count: > 0 } files }
                ? new(from, files.Where(f => f.Path is { Length: > 0 }).Select(f => new DataLeftoverFile(f.Path!, f.Reason ?? "")).ToList()) : null;
            return new DataPlaces { Root = Usable(file.Root) ? file.Root : null, Parts = parts, Leftover = leftover is { Files.Count: > 0 } ? leftover : null };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return DataPlaces.Defaults; }
    }

    // Writes where the data is, through a temporary file; the default places leave no file behind.
    public static void Save(DataPlaces places)
    {
        Directory.CreateDirectory(Default);
        string path = PlacePath;
        if (places.Root is null && places.Parts.Count == 0 && places.Leftover is null)
        {
            if (File.Exists(path)) File.Delete(path);
            Places = places;
            return;
        }
        var file = new PlaceFileData
        {
            Root = places.Root,
            Parts = places.Parts.ToDictionary(pair => pair.Key.ToString().ToLowerInvariant(), pair => pair.Value),
            Leftover = places.Leftover is { } left ? new() { Folder = left.Folder, Files = [.. left.Files.Select(f => new LeftoverFileData { Path = f.Path, Reason = f.Reason })] } : null,
        };
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, Json));
        File.Move(temp, path, true);
        Places = places;
    }

    private static bool Usable(string? folder) => folder is { Length: > 0 } && Path.IsPathFullyQualified(folder);

    // The folder BrimDeck uses inside the one the user chose: chosen\BrimDeck. A chosen folder named BrimDeck is used itself only
    // when it is BrimDeck's (empty, or holding BrimDeck's data), so a folder of the user's own is never taken over, nor deleted
    // with BrimDeck's data later.
    public static string Inside(string chosen)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(chosen));
        if (!string.Equals(Path.GetFileName(full), FolderName, StringComparison.OrdinalIgnoreCase)) return Path.Combine(full, FolderName);
        try
        {
            if (!Directory.Exists(full) || !Directory.EnumerateFileSystemEntries(full).Any() || File.Exists(Path.Combine(full, "settings.json"))
                || Enum.GetValues<DataPart>().SelectMany(Names).Any(name => File.Exists(Path.Combine(full, name)) || Directory.Exists(Path.Combine(full, name))))
                return full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Path.Combine(full, FolderName);
    }

    public static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    // Whether inner is folder itself or inside it.
    public static bool Within(string inner, string folder)
    {
        string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inner)) + Path.DirectorySeparatorChar;
        string b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed class PlaceFileData
    {
        [JsonPropertyName("root")] public string? Root { get; set; }
        [JsonPropertyName("parts")] public Dictionary<string, string>? Parts { get; set; }
        [JsonPropertyName("leftover")] public LeftoverData? Leftover { get; set; }
    }
    private sealed class LeftoverData
    {
        [JsonPropertyName("folder")] public string? Folder { get; set; }
        [JsonPropertyName("files")] public List<LeftoverFileData>? Files { get; set; }
    }
    private sealed class LeftoverFileData
    {
        [JsonPropertyName("path")] public string? Path { get; set; }
        [JsonPropertyName("reason")] public string? Reason { get; set; }
    }
}
