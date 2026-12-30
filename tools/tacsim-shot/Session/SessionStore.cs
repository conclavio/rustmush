using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TacSimShot.Models;
using TacSimShot.Png;

namespace TacSimShot.Session;

/// <summary>
/// Persists sequential tutorial-order screenshot metadata in manifest.json and maintains a
/// self-contained dark-mode HTML contact sheet (index.html) with built-in PNG iTXt chunk inspection.
/// </summary>
public sealed partial class SessionStore
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Folder of a session (or of the root) that keeps what undo and delete took away.</summary>
    public const string UndoneFolderName = "undone";

    /// <summary>Hidden folder storing poster frames for recorded video clips.</summary>
    public const string PostersFolderName = ".posters";

    private readonly object _gate = new();
    public string OutputDirectory { get; }
    public string ManifestPath => Path.Combine(OutputDirectory, "manifest.json");
    public string IndexHtmlPath => Path.Combine(OutputDirectory, "index.html");
    public string UndoneDirectory => Path.Combine(OutputDirectory, UndoneFolderName);
    public string PostersDirectory => Path.Combine(OutputDirectory, PostersFolderName);
    public SessionManifest Manifest { get; private set; }

    /// <summary>What was repaired when the session was opened, or null.</summary>
    public string? Notice { get; }

    /// <summary>What the last write could not do although the shot itself is safe, or null.</summary>
    public string? LastWarning { get; private set; }

    [GeneratedRegex(@"^(\d{3,})_(.*)\.(png|mp4)$", RegexOptions.IgnoreCase)]
    private static partial Regex SeqFileRegex();

    public SessionStore(string outputDirectory, string? sessionName = null, string? description = null)
    {
        OutputDirectory = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(OutputDirectory);
        using var pathLock = PathLock.Take(OutputDirectory, LockTimeout);
        Manifest = LoadManifest(NewManifest(sessionName ?? Path.GetFileName(OutputDirectory), description), out string? notice);
        Notice = notice;
    }

    /// <summary>
    /// Reads manifest.json as it is on the disk now and adds the PNG files that it does not list.
    /// A file that cannot be read is an error, never an empty session. A damaged one is kept
    /// beside the new one, and <paramref name="basis"/> takes its place.
    /// </summary>
    private SessionManifest LoadManifest(SessionManifest basis, out string? notice)
    {
        var notices = new List<string>();
        SessionManifest? manifest = null;
        if (File.Exists(ManifestPath))
        {
            string json = AtomicFile.Retry(() => File.ReadAllText(ManifestPath));
            try
            {
                manifest = JsonSerializer.Deserialize<SessionManifest>(json, TacSimJsonOptions.Pretty);
            }
            catch (JsonException)
            {
                // Damaged; handled below
            }

            if (manifest?.Shots == null)
            {
                manifest = null;
                string bad = $"{ManifestPath}.bad-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}";
                AtomicFile.Retry(() => File.Move(ManifestPath, bad));
                notices.Add($"manifest.json was damaged and is kept as {Path.GetFileName(bad)}.");
            }
        }

        manifest ??= new SessionManifest
        {
            SchemaVersion = basis.SchemaVersion,
            SessionName = basis.SessionName,
            Description = basis.Description,
            CreatedAtUtc = basis.CreatedAtUtc,
            UpdatedAtUtc = basis.UpdatedAtUtc,
            NextSequence = basis.NextSequence,
            Shots = new List<SessionShotEntry>(basis.Shots)
        };

        // Defense-in-depth: drop any crafted manifest entry whose FileName contains path separators or traversal
        manifest.Shots.RemoveAll(s => !IsSafeBareFileName(s.FileName));

        AddUnlistedShots(manifest, notices);
        notice = notices.Count > 0 ? string.Join(" ", notices) : null;
        return manifest;
    }

    internal static bool IsSafeBareFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        if (fileName is "." or "..") return false;
        if (Path.IsPathRooted(fileName)) return false;
        if (fileName.IndexOfAny(['\\', '/', ':']) >= 0) return false;
        return string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal);
    }

    private void AddUnlistedShots(SessionManifest manifest, List<string> notices)
    {
        var listed = new HashSet<string>(manifest.Shots.Select(s => s.FileName), StringComparer.OrdinalIgnoreCase);
        var found = new List<SessionShotEntry>();
        int maxSeq = manifest.Shots.Count > 0 ? manifest.Shots.Max(s => s.Sequence) : 0;
        int damaged = 0;

        foreach (string file in Directory.EnumerateFiles(OutputDirectory, "*.*")
            .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(file);
            var m = SeqFileRegex().Match(name);
            if (!m.Success || !int.TryParse(m.Groups[1].Value, out int n)) continue;
            maxSeq = Math.Max(maxSeq, n);
            if (listed.Contains(name)) continue;
            try
            {
                if (m.Groups[3].Value.Equals("mp4", StringComparison.OrdinalIgnoreCase))
                    found.Add(ReadEntryFromVideo(file, n, m.Groups[2].Value));
                else
                    found.Add(ReadEntryFromPng(file, n, m.Groups[2].Value));
            }
            catch (InvalidDataException)
            {
                damaged++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Held by another program; the next load finds it
            }
        }

        // A file whose number is taken (put back by hand after the number was used again) goes to the end
        var taken = manifest.Shots.Select(s => s.Sequence).ToHashSet();
        foreach (var entry in found)
        {
            if (!taken.Add(entry.Sequence))
                entry.Sequence = ++maxSeq;
            manifest.Shots.Add(entry);
        }
        manifest.Shots.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));

        // Guarantee NextSequence is strictly greater than any recorded shot or existing NNN_*.png on disk
        manifest.NextSequence = Math.Max(manifest.NextSequence, maxSeq + 1);

        if (found.Count > 0) notices.Add($"{found.Count} PNG file(s) that the list did not have were added to it.");
        if (damaged > 0) notices.Add($"{damaged} PNG file(s) are damaged and not in the list.");
    }

    private static SessionShotEntry ReadEntryFromPng(string path, int sequence, string slug)
    {
        byte[] png = File.ReadAllBytes(path);
        if (png.AsSpan().LastIndexOf("IEND"u8) < 0)
            throw new InvalidDataException("The PNG file is cut off.");
        var chunks = PngMetadataCodec.ReadTextChunks(png);
        MetaChunk? meta = null;
        if (chunks.TryGetValue(PngChunkKeywords.Meta, out var metaChunk))
        {
            try { meta = JsonSerializer.Deserialize<MetaChunk>(metaChunk.Text, TacSimJsonOptions.Pretty); }
            catch (JsonException) { }
        }

        int annotationCount = 0;
        if (chunks.TryGetValue(PngChunkKeywords.Annotations, out var annChunk))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<AnnotationsChunk>(annChunk.Text, TacSimJsonOptions.Pretty);
                annotationCount = parsed?.Items?.Count ?? 0;
            }
            catch (JsonException) { }
        }

        return new SessionShotEntry
        {
            Sequence = sequence,
            FileName = Path.GetFileName(path),
            MediaKind = "image",
            CapturedAtUtc = meta?.CapturedAtUtc ?? File.GetLastWriteTimeUtc(path).ToString("O"),
            InferredTitle = string.IsNullOrWhiteSpace(meta?.InferredTitle) ? slug : meta.InferredTitle,
            DesignNote = meta?.DesignNote,
            TriageStatus = meta?.TriageStatus,
            Location = meta?.Location ?? string.Empty,
            RoomId = meta?.RoomId,
            Stage = meta?.Stage,
            ActiveScreen = meta?.ActiveScreen,
            OpenModals = meta?.OpenModals ?? new(),
            ActiveTabs = meta?.ActiveTabs ?? new(),
            Tags = meta?.Tags ?? new(),
            Width = meta?.Window?.Width ?? 0,
            Height = meta?.Window?.Height ?? 0,
            FileSizeBytes = png.LongLength,
            MemoryAttached = meta?.Diagnostics?.MemoryAttached ?? false,
            WarningCount = meta?.Diagnostics?.Warnings?.Count ?? 0,
            AnnotationCount = annotationCount,
            PanelFeedKeys = meta?.PanelFeedKeys ?? new(),
            ChunksPresent = chunks.Keys.ToList(),
            CaptureRegion = meta?.CaptureRegion
        };
    }

    private SessionShotEntry ReadEntryFromVideo(string path, int sequence, string slug)
    {
        var fi = new FileInfo(path);
        if (fi.Length < 32)
            throw new InvalidDataException("The MP4 file is empty or cut off.");

        string stem = Path.GetFileNameWithoutExtension(path);
        string sidecarName = $"{stem}.tacsim.json";
        string sidecarPath = Path.Combine(OutputDirectory, sidecarName);
        string posterRel = $"{PostersFolderName}/{stem}.png";
        string posterPath = Path.Combine(PostersDirectory, $"{stem}.png");

        MetaChunk? meta = null;
        if (File.Exists(sidecarPath))
        {
            try
            {
                var sidecar = JsonSerializer.Deserialize<VideoMetadataSidecar>(File.ReadAllText(sidecarPath), TacSimJsonOptions.Pretty);
                meta = sidecar?.Meta;
            }
            catch (JsonException) { }
        }

        return new SessionShotEntry
        {
            Sequence = sequence,
            FileName = Path.GetFileName(path),
            MediaKind = "video",
            CapturedAtUtc = meta?.CapturedAtUtc ?? fi.LastWriteTimeUtc.ToString("O"),
            InferredTitle = string.IsNullOrWhiteSpace(meta?.InferredTitle) ? $"{slug} [Video]" : meta.InferredTitle,
            DesignNote = meta?.DesignNote,
            TriageStatus = meta?.TriageStatus,
            Location = meta?.Location ?? string.Empty,
            RoomId = meta?.RoomId,
            Stage = meta?.Stage,
            ActiveScreen = meta?.ActiveScreen,
            OpenModals = meta?.OpenModals ?? new(),
            ActiveTabs = meta?.ActiveTabs ?? new(),
            Tags = meta?.Tags ?? new() { "video" },
            Width = meta?.Window?.Width ?? 0,
            Height = meta?.Window?.Height ?? 0,
            FileSizeBytes = fi.Length,
            MemoryAttached = meta?.Diagnostics?.MemoryAttached ?? false,
            WarningCount = meta?.Diagnostics?.Warnings?.Count ?? 0,
            PanelFeedKeys = meta?.PanelFeedKeys ?? new(),
            ChunksPresent = new(),
            CaptureRegion = meta?.CaptureRegion,
            DurationSeconds = meta?.Video?.DurationSeconds,
            FrameCount = meta?.Video?.FrameCount,
            AverageFps = meta?.Video?.AverageFps,
            PosterFileName = File.Exists(posterPath) ? posterRel : null,
            MetadataSidecarFileName = File.Exists(sidecarPath) ? sidecarName : null
        };
    }

    private static SessionManifest NewManifest(string sessionName, string? description = null)
    {
        string now = DateTime.UtcNow.ToString("O");
        return new SessionManifest
        {
            SchemaVersion = 1,
            SessionName = sessionName,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            NextSequence = 1,
            Shots = new List<SessionShotEntry>()
        };
    }

    /// <summary>
    /// Every write goes through here: the change is made to the manifest as it is on the disk now,
    /// so that another tacsim-shot on the same session loses nothing.
    /// </summary>
    private T Change<T>(Func<SessionManifest, T> change, bool writeIndex = true)
    {
        lock (_gate)
        {
            using var pathLock = PathLock.Take(OutputDirectory, LockTimeout);
            LastWarning = null;
            var manifest = LoadManifest(Manifest, out string? _);
            T result = change(manifest);
            SaveManifest(manifest);
            Manifest = manifest;
            if (writeIndex) TryWriteIndexHtml();
            return result;
        }
    }

    public int ReserveNextSequence()
    {
        lock (_gate)
        {
            int Reserve(SessionManifest manifest)
            {
                int seq = manifest.NextSequence;
                // Ensure no existing PNG or MP4 starts with this sequence prefix
                while (Directory.EnumerateFiles(OutputDirectory, $"{seq:D3}_*.png").Any() ||
                       Directory.EnumerateFiles(OutputDirectory, $"{seq:D3}_*.mp4").Any())
                    seq++;
                manifest.NextSequence = seq + 1;
                return seq;
            }

            try
            {
                // Saved at once, so that no other tacsim-shot takes the same number
                return Change(Reserve, writeIndex: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Reserve(Manifest); // The picture matters more than the list
            }
        }
    }

    /// <summary>
    /// Writes the PNG and lists it. When only the list fails, the shot counts as taken:
    /// <see cref="LastWarning"/> tells of it, and the next write or start lists the file.
    /// </summary>
    public string SaveShot(SessionShotEntry entry, byte[] png)
    {
        string path = Path.Combine(OutputDirectory, entry.FileName);
        AtomicFile.Write(path, png);
        try
        {
            RecordShot(entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_gate)
            {
                AddEntry(Manifest, entry);
                LastWarning = $"The picture is saved, but manifest.json could not be written: {ex.Message}";
            }
        }
        return path;
    }

    /// <summary>
    /// Moves a completed MP4 recording into the session, writes its poster frame and JSON sidecar,
    /// and records it in manifest.json + index.html.
    /// </summary>
    public string SaveVideo(SessionShotEntry entry, string tempMp4Path, byte[]? posterPngBytes, VideoMetadataSidecar sidecar)
    {
        string stem = Path.GetFileNameWithoutExtension(entry.FileName);
        string videoPath = Path.Combine(OutputDirectory, entry.FileName);
        string sidecarName = $"{stem}.tacsim.json";
        string sidecarPath = Path.Combine(OutputDirectory, sidecarName);

        // Compute size and write companion poster & sidecar BEFORE publishing the final .mp4
        // so concurrent scanners or partial failures never observe a metadata-less video file.
        entry.FileSizeBytes = new FileInfo(tempMp4Path).Length;

        if (posterPngBytes is { Length: > 0 })
        {
            Directory.CreateDirectory(PostersDirectory);
            string posterFile = Path.Combine(PostersDirectory, $"{stem}.png");
            AtomicFile.Write(posterFile, posterPngBytes);
            entry.PosterFileName = $"{PostersFolderName}/{stem}.png";
            if (sidecar.Meta.Video != null) sidecar.Meta.Video.PosterFileName = entry.PosterFileName;
        }

        entry.MetadataSidecarFileName = sidecarName;
        if (sidecar.Meta.Video != null) sidecar.Meta.Video.MetadataSidecarFileName = sidecarName;
        AtomicFile.Write(sidecarPath, JsonSerializer.Serialize(sidecar, TacSimJsonOptions.Compact));

        AtomicFile.Retry(() => File.Move(tempMp4Path, videoPath, overwrite: false));

        try
        {
            RecordShot(entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_gate)
            {
                AddEntry(Manifest, entry);
                LastWarning = $"The video is saved, but manifest.json could not be written: {ex.Message}";
            }
        }
        return videoPath;
    }

    public void RecordShot(SessionShotEntry entry) => Change(manifest =>
    {
        AddEntry(manifest, entry);
        manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
        return true;
    });

    private static void AddEntry(SessionManifest manifest, SessionShotEntry entry)
    {
        // The load can have added the file already
        manifest.Shots.RemoveAll(s => s.FileName.Equals(entry.FileName, StringComparison.OrdinalIgnoreCase));
        manifest.Shots.Add(entry);
        manifest.Shots.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
        manifest.NextSequence = Math.Max(manifest.NextSequence, entry.Sequence + 1);
    }

    public SessionShotEntry? UndoLastShot() => TakeAway(manifest => manifest.Shots.Count - 1);

    public SessionShotEntry? DeleteShot(int sequence) =>
        TakeAway(manifest => manifest.Shots.FindIndex(s => s.Sequence == sequence));

    /// <summary>
    /// Takes a shot out of the list and moves its PNG to the folder "undone", with its manifest
    /// entry beside it. Nothing is deleted.
    /// </summary>
    private SessionShotEntry? TakeAway(Func<SessionManifest, int> find)
    {
        Action? putBack = null;
        try
        {
            return Change(manifest =>
            {
                int idx = find(manifest);
                if (idx < 0) return null;

                var removed = manifest.Shots[idx];
                putBack = MoveToUndone(removed);
                manifest.Shots.RemoveAt(idx);

                // The number is free again, unless a later one was already given out
                if (manifest.NextSequence == removed.Sequence + 1)
                    manifest.NextSequence = manifest.Shots.Count > 0 ? manifest.Shots.Max(s => s.Sequence) + 1 : 1;
                manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
                return removed;
            });
        }
        catch
        {
            putBack?.Invoke();
            throw;
        }
    }

    /// <summary>Returns the action that puts the file back.</summary>
    private Action MoveToUndone(SessionShotEntry entry)
    {
        Directory.CreateDirectory(UndoneDirectory);
        string ext = Path.GetExtension(entry.FileName);
        if (string.IsNullOrEmpty(ext)) ext = ".png";
        string stem = Path.GetFileNameWithoutExtension(entry.FileName);
        string name = stem;
        for (int i = 2;
            File.Exists(Path.Combine(UndoneDirectory, name + ext)) ||
            File.Exists(Path.Combine(UndoneDirectory, name + ".json")) ||
            File.Exists(Path.Combine(UndoneDirectory, name + ".tacsim.json")) ||
            File.Exists(Path.Combine(UndoneDirectory, name + ".poster.png"));
            i++)
            name = $"{stem}-{i}";

        string from = Path.Combine(OutputDirectory, entry.FileName);
        string destMedia = Path.Combine(UndoneDirectory, name + ext);
        string json = Path.Combine(UndoneDirectory, name + ".json");
        bool hasMedia = File.Exists(from);

        string? fromSidecar = !string.IsNullOrEmpty(entry.MetadataSidecarFileName)
            ? Path.Combine(OutputDirectory, entry.MetadataSidecarFileName)
            : (entry.IsVideo ? Path.Combine(OutputDirectory, $"{stem}.tacsim.json") : null);
        string? destSidecar = fromSidecar != null && File.Exists(fromSidecar)
            ? Path.Combine(UndoneDirectory, name + ".tacsim.json")
            : null;

        string? fromPoster = !string.IsNullOrEmpty(entry.PosterFileName)
            ? Path.Combine(OutputDirectory, entry.PosterFileName.Replace('/', Path.DirectorySeparatorChar))
            : (entry.IsVideo ? Path.Combine(PostersDirectory, $"{stem}.png") : null);
        string? destPoster = fromPoster != null && File.Exists(fromPoster)
            ? Path.Combine(UndoneDirectory, name + ".poster.png")
            : null;

        void TryStep(Action step)
        {
            try { AtomicFile.Retry(step); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        void PutBack()
        {
            TryStep(() => { if (hasMedia && File.Exists(destMedia) && !File.Exists(from)) File.Move(destMedia, from); });
            TryStep(() => { if (destSidecar != null && fromSidecar != null && File.Exists(destSidecar) && !File.Exists(fromSidecar)) File.Move(destSidecar, fromSidecar); });
            TryStep(() => { if (destPoster != null && fromPoster != null && File.Exists(destPoster) && !File.Exists(fromPoster)) File.Move(destPoster, fromPoster); });
            TryStep(() => { if (File.Exists(json)) File.Delete(json); });
        }

        AtomicFile.Write(json, JsonSerializer.Serialize(entry, TacSimJsonOptions.Pretty));
        try
        {
            if (hasMedia) AtomicFile.Retry(() => File.Move(from, destMedia));
            if (destSidecar != null && fromSidecar != null) AtomicFile.Retry(() => File.Move(fromSidecar, destSidecar));
            if (destPoster != null && fromPoster != null) AtomicFile.Retry(() => File.Move(fromPoster, destPoster));
        }
        catch
        {
            PutBack();
            throw;
        }
        return PutBack;
    }

    public bool UpdateShotAnnotation(int sequence, string? newTitle, string? designNote) =>
        UpdateShotAnnotation(sequence, newTitle, designNote, out _);

    /// <summary>
    /// Saves title and note in the PNG first and then in the list. False when the shot is not in the session.
    /// <paramref name="savedInPng"/> is false when the file is missing or has no tacsim.meta chunk:
    /// the text is then in the list only.
    /// </summary>
    public bool UpdateShotAnnotation(int sequence, string? newTitle, string? designNote, out bool savedInPng) =>
        UpdateShotAnnotation(s => s.Sequence == sequence, newTitle, designNote, out savedInPng);

    /// <summary>The same for the shot with this PNG. A shot of another session is not in this one, whatever its number is.</summary>
    public bool UpdateShotAnnotation(string pngPath, string? newTitle, string? designNote, out bool savedInPng) =>
        UpdateShotAnnotation(
            s => string.Equals(Path.Combine(OutputDirectory, s.FileName), pngPath, StringComparison.OrdinalIgnoreCase),
            newTitle, designNote, out savedInPng);

    private bool UpdateShotAnnotation(Func<SessionShotEntry, bool> isTheShot, string? newTitle, string? designNote, out bool savedInPng)
    {
        bool inPng = false;
        bool found = Change(manifest =>
        {
            var entry = manifest.Shots.FirstOrDefault(isTheShot);
            if (entry == null) return false;

            string title = string.IsNullOrWhiteSpace(newTitle) ? entry.InferredTitle : newTitle.Trim();
            string? note = string.IsNullOrWhiteSpace(designNote) ? null : designNote.Trim();

            if (entry.IsVideo)
            {
                string? sidecarPath = !string.IsNullOrEmpty(entry.MetadataSidecarFileName)
                    ? Path.Combine(OutputDirectory, entry.MetadataSidecarFileName)
                    : Path.Combine(OutputDirectory, $"{Path.GetFileNameWithoutExtension(entry.FileName)}.tacsim.json");
                if (File.Exists(sidecarPath) &&
                    JsonNode.Parse(AtomicFile.Retry(() => File.ReadAllText(sidecarPath))) is JsonObject sidecarObj &&
                    sidecarObj["meta"] is JsonObject metaObj)
                {
                    metaObj["inferredTitle"] = title;
                    if (note == null) metaObj.Remove("designNote");
                    else metaObj["designNote"] = note;
                    AtomicFile.Write(sidecarPath, sidecarObj.ToJsonString(TacSimJsonOptions.Compact));
                    inPng = true;
                }
            }
            else
            {
                string pngPath = Path.Combine(OutputDirectory, entry.FileName);
                if (File.Exists(pngPath))
                {
                    byte[] pngBytes = AtomicFile.Retry(() => File.ReadAllBytes(pngPath));
                    var chunks = PngMetadataCodec.ReadTextChunks(pngBytes);
                    if (chunks.TryGetValue(PngChunkKeywords.Meta, out var metaChunk) &&
                        JsonNode.Parse(metaChunk.Text) is JsonObject meta)
                    {
                        // Only these two are changed, so that fields of a newer version stay
                        meta["inferredTitle"] = title;
                        if (note == null) meta.Remove("designNote");
                        else meta["designNote"] = note;
                        byte[] updatedPng = PngMetadataCodec.InjectItxtChunks(
                            pngBytes,
                            [new PngTextChunk(PngChunkKeywords.Meta, meta.ToJsonString(TacSimJsonOptions.Pretty), Compressed: false)]);
                        AtomicFile.Write(pngPath, updatedPng);
                        entry.FileSizeBytes = updatedPng.LongLength;
                        inPng = true;
                    }
                }
            }

            entry.InferredTitle = title;
            entry.DesignNote = note;
            manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            return true;
        });
        savedInPng = inPng;
        return found;
    }

    /// <summary>
    /// Reads non-destructive vector annotations stored in the PNG `tacsim.annotations` iTXt chunk.
    /// </summary>
    public static AnnotationsChunk ReadCanvasAnnotations(string pngPath)
    {
        if (string.IsNullOrWhiteSpace(pngPath) || !File.Exists(pngPath))
            return new AnnotationsChunk();
        try
        {
            var chunks = PngMetadataCodec.ReadTextChunksFromFile(pngPath);
            if (chunks.TryGetValue(PngChunkKeywords.Annotations, out var chunk) && !string.IsNullOrWhiteSpace(chunk.Text))
            {
                var parsed = JsonSerializer.Deserialize<AnnotationsChunk>(chunk.Text, TacSimJsonOptions.Pretty);
                if (parsed != null)
                {
                    parsed.Items ??= new();
                    return parsed;
                }
            }
        }
        catch { }
        return new AnnotationsChunk();
    }

    /// <summary>
    /// Persists non-destructive canvas annotations directly into the PNG's `tacsim.annotations` iTXt chunk
    /// (without modifying the raw image IDAT pixels) and updates the manifest's annotation badge count.
    /// </summary>
    public bool SaveCanvasAnnotations(string pngPath, AnnotationsChunk annotations)
    {
        if (string.IsNullOrWhiteSpace(pngPath) || !File.Exists(pngPath))
            return false;

        annotations.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
        annotations.RenumberPins();
        string json = JsonSerializer.Serialize(annotations, TacSimJsonOptions.Pretty);

        return Change(manifest =>
        {
            byte[] pngBytes = AtomicFile.Retry(() => File.ReadAllBytes(pngPath));
            var existingChunks = PngMetadataCodec.ReadTextChunks(pngBytes);
            var toWrite = new List<PngTextChunk>
            {
                new(PngChunkKeywords.Annotations, json, Compressed: false)
            };

            if (existingChunks.TryGetValue(PngChunkKeywords.Schema, out var schemaChunk))
            {
                try
                {
                    if (JsonNode.Parse(schemaChunk.Text) is JsonObject schemaObj &&
                        schemaObj["chunks"] is JsonArray chunksArr)
                    {
                        bool alreadyListed = chunksArr.Any(n => string.Equals(n?.ToString(), PngChunkKeywords.Annotations, StringComparison.Ordinal));
                        if (!alreadyListed)
                        {
                            chunksArr.Add(PngChunkKeywords.Annotations);
                            toWrite.Add(new PngTextChunk(PngChunkKeywords.Schema, schemaObj.ToJsonString(TacSimJsonOptions.Compact), Compressed: false));
                        }
                    }
                }
                catch (JsonException) { }
            }

            byte[] updated = PngMetadataCodec.InjectItxtChunks(pngBytes, toWrite);
            AtomicFile.Write(pngPath, updated);

            var entry = manifest.Shots.FirstOrDefault(s =>
                string.Equals(Path.Combine(OutputDirectory, s.FileName), pngPath, StringComparison.OrdinalIgnoreCase));
            if (entry != null)
            {
                entry.FileSizeBytes = updated.LongLength;
                entry.AnnotationCount = annotations.Items.Count;
                if (!entry.ChunksPresent.Contains(PngChunkKeywords.Annotations))
                    entry.ChunksPresent.Add(PngChunkKeywords.Annotations);
            }
            manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            return true;
        });
    }

    /// <summary>
    /// Bulk-updates triage status and/or tags across one or more shots, persisting directly into each PNG's `tacsim.meta` chunk.
    /// </summary>
    public int UpdateShotsTriageAndTags(
        IEnumerable<int> sequences,
        string? triageStatus,
        bool setTriageStatus,
        string? addTag = null,
        string? removeTag = null)
    {
        var seqSet = new HashSet<int>(sequences);
        if (seqSet.Count == 0) return 0;

        string? normalizedStatus = string.IsNullOrWhiteSpace(triageStatus) || triageStatus.Equals("None", StringComparison.OrdinalIgnoreCase)
            ? null
            : triageStatus.Trim();
        string? tagToAdd = string.IsNullOrWhiteSpace(addTag) ? null : addTag.Trim();
        string? tagToRemove = string.IsNullOrWhiteSpace(removeTag) ? null : removeTag.Trim();

        return Change(manifest =>
        {
            int changed = 0;
            foreach (var entry in manifest.Shots)
            {
                if (!seqSet.Contains(entry.Sequence)) continue;
                if (setTriageStatus)
                    entry.TriageStatus = normalizedStatus;
                if (tagToAdd != null && !entry.Tags.Contains(tagToAdd, StringComparer.OrdinalIgnoreCase))
                    entry.Tags.Add(tagToAdd);
                if (tagToRemove != null)
                    entry.Tags.RemoveAll(t => t.Equals(tagToRemove, StringComparison.OrdinalIgnoreCase));

                if (entry.IsVideo)
                {
                    string sidecarPath = !string.IsNullOrEmpty(entry.MetadataSidecarFileName)
                        ? Path.Combine(OutputDirectory, entry.MetadataSidecarFileName)
                        : Path.Combine(OutputDirectory, $"{Path.GetFileNameWithoutExtension(entry.FileName)}.tacsim.json");
                    PatchVideoSidecarMetadata(sidecarPath, (metaObj, _) =>
                    {
                        if (setTriageStatus)
                        {
                            if (normalizedStatus == null) metaObj.Remove("triageStatus");
                            else metaObj["triageStatus"] = normalizedStatus;
                        }
                        if (tagToAdd != null || tagToRemove != null)
                        {
                            var arr = new JsonArray();
                            foreach (string t in entry.Tags) arr.Add(t);
                            metaObj["tags"] = arr;
                        }
                    });
                }
                else
                {
                    string pngPath = Path.Combine(OutputDirectory, entry.FileName);
                    if (File.Exists(pngPath))
                    {
                        try
                        {
                            byte[] pngBytes = AtomicFile.Retry(() => File.ReadAllBytes(pngPath));
                            var chunks = PngMetadataCodec.ReadTextChunks(pngBytes);
                            if (chunks.TryGetValue(PngChunkKeywords.Meta, out var metaChunk) &&
                                JsonNode.Parse(metaChunk.Text) is JsonObject metaObj)
                            {
                                if (setTriageStatus)
                                {
                                    if (normalizedStatus == null) metaObj.Remove("triageStatus");
                                    else metaObj["triageStatus"] = normalizedStatus;
                                }
                                if (tagToAdd != null || tagToRemove != null)
                                {
                                    var arr = new JsonArray();
                                    foreach (string t in entry.Tags) arr.Add(t);
                                    metaObj["tags"] = arr;
                                }
                                byte[] updated = PngMetadataCodec.InjectItxtChunks(
                                    pngBytes,
                                    [new PngTextChunk(PngChunkKeywords.Meta, metaObj.ToJsonString(TacSimJsonOptions.Pretty), Compressed: false)]);
                                AtomicFile.Write(pngPath, updated);
                                entry.FileSizeBytes = updated.LongLength;
                            }
                        }
                        catch (Exception ex) when (ex is InvalidDataException or JsonException)
                        {
                            LastWarning = $"Updated manifest for {entry.FileName}, but PNG metadata could not be rewritten: {ex.Message}";
                        }
                    }
                }
                changed++;
            }
            if (changed > 0) manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            return changed;
        });
    }

    private static void PatchVideoSidecarMetadata(string sidecarPath, Action<JsonObject, JsonObject?> patch)
    {
        if (!File.Exists(sidecarPath)) return;
        try
        {
            if (JsonNode.Parse(AtomicFile.Retry(() => File.ReadAllText(sidecarPath))) is JsonObject sidecarObj &&
                sidecarObj["meta"] is JsonObject metaObj)
            {
                patch(metaObj, metaObj["video"] as JsonObject);
                AtomicFile.Write(sidecarPath, sidecarObj.ToJsonString(TacSimJsonOptions.Compact));
            }
        }
        catch { }
    }

    /// <summary>
    /// Reorders shots into the supplied sequence order using a collision-safe, transactional
    /// two-phase file rename with automatic reverse rollback on any mid-flight I/O failure.
    /// </summary>
    public bool ReorderShots(IReadOnlyList<int> orderedSequences)
    {
        if (orderedSequences.Count == 0) return false;
        return Change(manifest =>
        {
            var bySeq = manifest.Shots.ToDictionary(s => s.Sequence);
            var ordered = new List<SessionShotEntry>();
            var seen = new HashSet<int>();
            foreach (int seq in orderedSequences)
            {
                if (bySeq.TryGetValue(seq, out var e) && seen.Add(seq))
                    ordered.Add(e);
            }
            // Append any shots not explicitly listed so nothing is ever lost
            foreach (var e in manifest.Shots)
            {
                if (seen.Add(e.Sequence))
                    ordered.Add(e);
            }
            if (ordered.Count != manifest.Shots.Count) return false;

            string nonce = Guid.NewGuid().ToString("N")[..6];
            var plan = new List<(
                SessionShotEntry Entry,
                string SrcMedia, string TmpMedia, string DstMedia,
                string? SrcSidecar, string? TmpSidecar, string? DstSidecar, string? NewSidecarName,
                string? SrcPoster, string? TmpPoster, string? DstPoster, string? NewPosterRel,
                int NewSeq, string NewFileName)>();

            var participatingSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < ordered.Count; i++)
            {
                var entry = ordered[i];
                string srcMedia = Path.Combine(OutputDirectory, entry.FileName);
                string ext = Path.GetExtension(entry.FileName);
                if (string.IsNullOrEmpty(ext)) ext = entry.IsVideo ? ".mp4" : ".png";
                var match = SeqFileRegex().Match(entry.FileName);
                string slug = match.Success ? match.Groups[2].Value : Path.GetFileNameWithoutExtension(entry.FileName);

                int newSeq = i + 1;
                string newStem = $"{newSeq:D3}_{slug}";
                string newFileName = $"{newStem}{ext}";
                string tmpMedia = Path.Combine(OutputDirectory, $".reorder-{nonce}-{i}{ext}");
                string dstMedia = Path.Combine(OutputDirectory, newFileName);
                if (File.Exists(srcMedia)) participatingSources.Add(Path.GetFullPath(srcMedia));

                string? srcSidecar = null, tmpSidecar = null, dstSidecar = null, newSidecarName = null;
                if (entry.IsVideo)
                {
                    string scCandidate = !string.IsNullOrEmpty(entry.MetadataSidecarFileName)
                        ? Path.Combine(OutputDirectory, entry.MetadataSidecarFileName)
                        : Path.Combine(OutputDirectory, $"{Path.GetFileNameWithoutExtension(entry.FileName)}.tacsim.json");
                    if (File.Exists(scCandidate))
                    {
                        srcSidecar = scCandidate;
                        tmpSidecar = Path.Combine(OutputDirectory, $".reorder-{nonce}-{i}.tacsim.json");
                        newSidecarName = $"{newStem}.tacsim.json";
                        dstSidecar = Path.Combine(OutputDirectory, newSidecarName);
                        participatingSources.Add(Path.GetFullPath(srcSidecar));
                    }
                }

                string? srcPoster = null, tmpPoster = null, dstPoster = null, newPosterRel = null;
                if (entry.IsVideo)
                {
                    string pCandidate = !string.IsNullOrEmpty(entry.PosterFileName)
                        ? Path.Combine(OutputDirectory, entry.PosterFileName.Replace('/', Path.DirectorySeparatorChar))
                        : Path.Combine(PostersDirectory, $"{Path.GetFileNameWithoutExtension(entry.FileName)}.png");
                    if (File.Exists(pCandidate))
                    {
                        srcPoster = pCandidate;
                        tmpPoster = Path.Combine(PostersDirectory, $".reorder-{nonce}-{i}.png");
                        newPosterRel = $"{PostersFolderName}/{newStem}.png";
                        dstPoster = Path.Combine(PostersDirectory, $"{newStem}.png");
                        participatingSources.Add(Path.GetFullPath(srcPoster));
                    }
                }

                plan.Add((entry, srcMedia, tmpMedia, dstMedia, srcSidecar, tmpSidecar, dstSidecar, newSidecarName, srcPoster, tmpPoster, dstPoster, newPosterRel, newSeq, newFileName));
            }

            // Pre-check Phase 2 targets against any untracked/damaged file on disk before moving anything
            void EnsureNoExternalCollision(string? targetPath)
            {
                if (string.IsNullOrEmpty(targetPath) || !File.Exists(targetPath)) return;
                if (!participatingSources.Contains(Path.GetFullPath(targetPath)))
                    throw new IOException($"Cannot reorder: untracked file '{Path.GetFileName(targetPath)}' already exists at target path.");
            }
            foreach (var item in plan)
            {
                if (File.Exists(item.SrcMedia)) EnsureNoExternalCollision(item.DstMedia);
                if (item.SrcSidecar != null) EnsureNoExternalCollision(item.DstSidecar);
                if (item.SrcPoster != null) EnsureNoExternalCollision(item.DstPoster);
            }

            // Execute all Phase 1 and Phase 2 filesystem moves atomically with full reverse rollback
            var completedMoves = new List<(string From, string To)>(plan.Count * 4);
            void TrackedMove(string from, string to)
            {
                AtomicFile.Retry(() => File.Move(from, to));
                completedMoves.Add((from, to));
            }

            try
            {
                // Phase 1: source -> temp
                foreach (var item in plan)
                {
                    if (File.Exists(item.SrcMedia)) TrackedMove(item.SrcMedia, item.TmpMedia);
                    if (item.SrcSidecar != null && item.TmpSidecar != null) TrackedMove(item.SrcSidecar, item.TmpSidecar);
                    if (item.SrcPoster != null && item.TmpPoster != null) TrackedMove(item.SrcPoster, item.TmpPoster);
                }

                // Phase 2: temp -> final
                foreach (var item in plan)
                {
                    if (File.Exists(item.TmpMedia)) TrackedMove(item.TmpMedia, item.DstMedia);
                    if (item.TmpSidecar != null && item.DstSidecar != null && File.Exists(item.TmpSidecar))
                        TrackedMove(item.TmpSidecar, item.DstSidecar);
                    if (item.TmpPoster != null && item.DstPoster != null && File.Exists(item.TmpPoster))
                        TrackedMove(item.TmpPoster, item.DstPoster);
                }
            }
            catch
            {
                for (int m = completedMoves.Count - 1; m >= 0; m--)
                {
                    var (origFrom, movedTo) = completedMoves[m];
                    try
                    {
                        AtomicFile.Retry(() =>
                        {
                            if (File.Exists(movedTo) && !File.Exists(origFrom))
                                File.Move(movedTo, origFrom);
                        });
                    }
                    catch { }
                }
                throw;
            }

            // Phase 3: best-effort embedded PNG tacsim.meta / video sidecar patching after all renames committed
            foreach (var item in plan)
            {
                if (!item.Entry.IsVideo && File.Exists(item.DstMedia))
                {
                    try
                    {
                        byte[] pngBytes = AtomicFile.Retry(() => File.ReadAllBytes(item.DstMedia));
                        var chunks = PngMetadataCodec.ReadTextChunks(pngBytes);
                        if (chunks.TryGetValue(PngChunkKeywords.Meta, out var mc) &&
                            JsonNode.Parse(mc.Text) is JsonObject metaObj)
                        {
                            metaObj["sequence"] = item.NewSeq;
                            metaObj["fileName"] = item.NewFileName;
                            byte[] updated = PngMetadataCodec.InjectItxtChunks(
                                pngBytes,
                                [new PngTextChunk(PngChunkKeywords.Meta, metaObj.ToJsonString(TacSimJsonOptions.Pretty), false)]);
                            AtomicFile.Write(item.DstMedia, updated);
                            item.Entry.FileSizeBytes = updated.LongLength;
                        }
                    }
                    catch { }
                }
                if (item.DstSidecar != null && item.NewSidecarName != null)
                {
                    PatchVideoSidecarMetadata(item.DstSidecar, (metaObj, videoObj) =>
                    {
                        metaObj["sequence"] = item.NewSeq;
                        metaObj["fileName"] = item.NewFileName;
                        if (videoObj != null)
                        {
                            videoObj["metadataSidecarFileName"] = item.NewSidecarName;
                            if (item.NewPosterRel != null) videoObj["posterFileName"] = item.NewPosterRel;
                        }
                    });
                    item.Entry.MetadataSidecarFileName = item.NewSidecarName;
                }
                if (item.NewPosterRel != null)
                    item.Entry.PosterFileName = item.NewPosterRel;

                item.Entry.Sequence = item.NewSeq;
                item.Entry.FileName = item.NewFileName;
            }

            manifest.Shots = ordered;
            manifest.NextSequence = ordered.Count + 1;
            manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            return true;
        });
    }

    /// <summary>
    /// Copies or moves selected shots cleanly into another session store, preserving all embedded PNG chunks
    /// and video sidecars with transactional staging and cleanup on failure.
    /// </summary>
    public int CopyOrMoveShotsToSession(IEnumerable<int> sequences, SessionStore targetStore, bool move)
    {
        string srcNorm = Path.TrimEndingDirectorySeparator(Path.GetFullPath(OutputDirectory));
        string dstNorm = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetStore.OutputDirectory));
        if (string.Equals(srcNorm, dstNorm, StringComparison.OrdinalIgnoreCase))
            return 0;

        var seqList = sequences.Distinct().OrderBy(s => s).ToList();
        if (seqList.Count == 0) return 0;

        // Snapshot authoritative source entries under lock before copying to targetStore
        List<SessionShotEntry> sourceShots;
        lock (_gate)
        using (PathLock.Take(OutputDirectory, LockTimeout))
        {
            Manifest = LoadManifest(Manifest, out _);
            var seqSet = seqList.ToHashSet();
            sourceShots = Manifest.Shots
                .Where(s => seqSet.Contains(s.Sequence))
                .OrderBy(s => s.Sequence)
                .ToList();
        }

        int transferred = 0;

        foreach (var entry in sourceShots)
        {
            string srcMedia = Path.Combine(OutputDirectory, entry.FileName);
            if (!File.Exists(srcMedia)) continue;

            var match = SeqFileRegex().Match(entry.FileName);
            string slug = match.Success ? match.Groups[2].Value : Path.GetFileNameWithoutExtension(entry.FileName);
            string ext = Path.GetExtension(entry.FileName);
            if (string.IsNullOrEmpty(ext)) ext = entry.IsVideo ? ".mp4" : ".png";

            int addedTargetSeq = -1;
            targetStore.Change(targetMan =>
            {
                int newSeq = Math.Max(targetMan.NextSequence, targetMan.Shots.Count > 0 ? targetMan.Shots.Max(s => s.Sequence) + 1 : 1);
                while (Directory.EnumerateFiles(targetStore.OutputDirectory, $"{newSeq:D3}_*").Any())
                    newSeq++;

                string newStem = $"{newSeq:D3}_{slug}";
                string newFile = $"{newStem}{ext}";
                string dstMedia = Path.Combine(targetStore.OutputDirectory, newFile);
                var createdFiles = new List<string>();

                try
                {
                    if (!entry.IsVideo)
                    {
                        byte[] pngBytes = AtomicFile.Retry(() => File.ReadAllBytes(srcMedia));
                        try
                        {
                            var chunks = PngMetadataCodec.ReadTextChunks(pngBytes);
                            if (chunks.TryGetValue(PngChunkKeywords.Meta, out var mc) &&
                                JsonNode.Parse(mc.Text) is JsonObject metaObj)
                            {
                                metaObj["sequence"] = newSeq;
                                metaObj["fileName"] = newFile;
                                pngBytes = PngMetadataCodec.InjectItxtChunks(
                                    pngBytes,
                                    [new PngTextChunk(PngChunkKeywords.Meta, metaObj.ToJsonString(TacSimJsonOptions.Pretty), false)]);
                            }
                        }
                        catch { }
                        AtomicFile.Write(dstMedia, pngBytes);
                        createdFiles.Add(dstMedia);
                    }
                    else
                    {
                        string tmpDst = Path.Combine(targetStore.OutputDirectory, $".copy-{Guid.NewGuid():N}{ext}");
                        try
                        {
                            File.Copy(srcMedia, tmpDst, overwrite: true);
                            AtomicFile.Retry(() => File.Move(tmpDst, dstMedia, overwrite: false));
                            createdFiles.Add(dstMedia);
                        }
                        catch
                        {
                            try { if (File.Exists(tmpDst)) File.Delete(tmpDst); } catch { }
                            throw;
                        }
                    }

                    string? newPoster = null;
                    if (entry.IsVideo)
                    {
                        string srcP = !string.IsNullOrEmpty(entry.PosterFileName)
                            ? Path.Combine(OutputDirectory, entry.PosterFileName.Replace('/', Path.DirectorySeparatorChar))
                            : Path.Combine(PostersDirectory, $"{Path.GetFileNameWithoutExtension(entry.FileName)}.png");
                        if (File.Exists(srcP))
                        {
                            Directory.CreateDirectory(targetStore.PostersDirectory);
                            newPoster = $"{PostersFolderName}/{newStem}.png";
                            string dstPoster = Path.Combine(targetStore.PostersDirectory, $"{newStem}.png");
                            AtomicFile.Write(dstPoster, AtomicFile.Retry(() => File.ReadAllBytes(srcP)));
                            createdFiles.Add(dstPoster);
                        }
                    }

                    string? newSidecar = null;
                    if (entry.IsVideo)
                    {
                        string srcSc = !string.IsNullOrEmpty(entry.MetadataSidecarFileName)
                            ? Path.Combine(OutputDirectory, entry.MetadataSidecarFileName)
                            : Path.Combine(OutputDirectory, $"{Path.GetFileNameWithoutExtension(entry.FileName)}.tacsim.json");
                        if (File.Exists(srcSc))
                        {
                            newSidecar = $"{newStem}.tacsim.json";
                            string dstSc = Path.Combine(targetStore.OutputDirectory, newSidecar);
                            AtomicFile.Write(dstSc, AtomicFile.Retry(() => File.ReadAllText(srcSc)));
                            createdFiles.Add(dstSc);
                            PatchVideoSidecarMetadata(dstSc, (metaObj, videoObj) =>
                            {
                                metaObj["sequence"] = newSeq;
                                metaObj["fileName"] = newFile;
                                if (videoObj != null)
                                {
                                    videoObj["metadataSidecarFileName"] = newSidecar;
                                    if (newPoster != null) videoObj["posterFileName"] = newPoster;
                                }
                            });
                        }
                    }

                    var cloned = new SessionShotEntry
                    {
                        Sequence = newSeq,
                        FileName = newFile,
                        MediaKind = entry.MediaKind,
                        CapturedAtUtc = entry.CapturedAtUtc,
                        InferredTitle = entry.InferredTitle,
                        DesignNote = entry.DesignNote,
                        TriageStatus = entry.TriageStatus,
                        Location = entry.Location,
                        RoomId = entry.RoomId,
                        Stage = entry.Stage,
                        ActiveScreen = entry.ActiveScreen,
                        OpenModals = new List<string>(entry.OpenModals),
                        ActiveTabs = new Dictionary<string, string>(entry.ActiveTabs),
                        Tags = new List<string>(entry.Tags),
                        Width = entry.Width,
                        Height = entry.Height,
                        FileSizeBytes = new FileInfo(dstMedia).Length,
                        MemoryAttached = entry.MemoryAttached,
                        WarningCount = entry.WarningCount,
                        AnnotationCount = entry.AnnotationCount,
                        PanelFeedKeys = new List<string>(entry.PanelFeedKeys),
                        ChunksPresent = new List<string>(entry.ChunksPresent),
                        CaptureRegion = entry.CaptureRegion,
                        DurationSeconds = entry.DurationSeconds,
                        FrameCount = entry.FrameCount,
                        AverageFps = entry.AverageFps,
                        PosterFileName = newPoster,
                        MetadataSidecarFileName = newSidecar
                    };
                    targetMan.Shots.Add(cloned);
                    targetMan.NextSequence = newSeq + 1;
                    targetMan.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
                    addedTargetSeq = newSeq;
                    return true;
                }
                catch
                {
                    foreach (string f in createdFiles)
                    {
                        try { if (File.Exists(f)) File.Delete(f); } catch { }
                    }
                    throw;
                }
            });

            if (move)
            {
                try
                {
                    DeleteShot(entry.Sequence);
                }
                catch
                {
                    if (addedTargetSeq > 0)
                    {
                        try { targetStore.DeleteShot(addedTargetSeq); } catch { }
                    }
                    throw;
                }
            }

            transferred++;
        }

        return transferred;
    }

    public void UpdateSessionDetails(string newName, string? description) => Change(manifest =>
    {
        if (!string.IsNullOrWhiteSpace(newName))
            manifest.SessionName = newName.Trim();
        manifest.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
        return true;
    });

    public void RebuildIndex() => Change(_ => true);

    private void SaveManifest(SessionManifest manifest) =>
        AtomicFile.Write(ManifestPath, JsonSerializer.Serialize(manifest, TacSimJsonOptions.Pretty));

    private void TryWriteIndexHtml()
    {
        try
        {
            WriteIndexHtml();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastWarning = $"index.html could not be written: {ex.Message}";
        }
    }

    private void WriteIndexHtml()
    {
        // Escape '<', '>', and '&' inside inline <script> JSON so no HTML5 end-tag
        // variant (e.g. `</script `, `</script\n>`, `<!--`) can ever break out.
        string manifestJson = JsonSerializer.Serialize(Manifest, TacSimJsonOptions.Compact)
            .Replace("<", "\\u003c", StringComparison.Ordinal)
            .Replace(">", "\\u003e", StringComparison.Ordinal)
            .Replace("&", "\\u0026", StringComparison.Ordinal);

        string html = $$"""
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width,initial-scale=1" />
<title>TacSim Design Session — {{System.Net.WebUtility.HtmlEncode(Manifest.SessionName)}}</title>
<style>
  :root { --bg:#0b1019; --panel:#131b29; --border:#25334a; --text:#e6edf7; --muted:#8fa3bf; --accent:#4ea8ff; --ok:#3ad29f; --warn:#f7b955; }
  * { box-sizing:border-box; }
  body { margin:0; font-family:Inter,Segoe UI,system-ui,sans-serif; background:var(--bg); color:var(--text); }
  header { position:sticky; top:0; z-index:20; display:flex; flex-wrap:wrap; align-items:center; justify-content:space-between; gap:12px; padding:14px 20px; background:rgba(11,16,25,.94); backdrop-filter:blur(8px); border-bottom:1px solid var(--border); }
  h1 { margin:0; font-size:18px; letter-spacing:.02em; }
  .sub { color:var(--muted); font-size:13px; }
  .toolbar { display:flex; gap:10px; align-items:center; flex-wrap:wrap; }
  input[type=search] { background:var(--panel); border:1px solid var(--border); color:var(--text); padding:7px 11px; border-radius:6px; min-width:240px; }
  .btn { background:#1b2840; color:var(--text); border:1px solid var(--border); padding:7px 12px; border-radius:6px; cursor:pointer; font-size:13px; }
  .btn:hover { border-color:var(--accent); }
  main { padding:20px; max-width:1700px; margin:0 auto; }
  .grid { display:grid; grid-template-columns:repeat(auto-fill,minmax(360px,1fr)); gap:16px; }
  .card { background:var(--panel); border:1px solid var(--border); border-radius:10px; overflow:hidden; cursor:pointer; transition:border-color .15s,transform .15s; display:flex; flex-direction:column; }
  .card:hover { border-color:var(--accent); transform:translateY(-2px); }
  .thumb-wrap { position:relative; aspect-ratio:16/9; background:#05080f; overflow:hidden; }
  .thumb-wrap img { width:100%; height:100%; object-fit:cover; display:block; }
  .seq { position:absolute; top:8px; left:8px; background:rgba(11,16,25,.88); border:1px solid var(--accent); color:#fff; font-weight:700; font-size:12px; padding:3px 8px; border-radius:5px; }
  .mem-pill { position:absolute; top:8px; right:8px; font-size:11px; padding:3px 7px; border-radius:5px; background:rgba(11,16,25,.88); border:1px solid var(--border); }
  .mem-pill.ok { color:var(--ok); border-color:rgba(58,210,159,.45); }
  .mem-pill.ocr { color:var(--warn); border-color:rgba(247,185,85,.45); }
  .body { padding:12px 14px; display:flex; flex-direction:column; gap:6px; }
  .title { font-weight:600; font-size:14px; line-height:1.35; }
  .meta { font-size:12px; color:var(--muted); display:flex; flex-wrap:wrap; gap:8px; }
  .tags { display:flex; flex-wrap:wrap; gap:5px; margin-top:2px; }
  .tag { font-size:11px; padding:2px 7px; border-radius:999px; background:#1a263b; color:#b7d0f2; border:1px solid #293b59; }
  .modal-bg { position:fixed; inset:0; background:rgba(4,7,12,.9); display:none; z-index:50; padding:20px; }
  .modal-bg.open { display:flex; gap:18px; }
  .modal-img-pane { flex:1; display:flex; flex-direction:column; gap:10px; min-width:0; }
  .modal-img-wrap { flex:1; display:flex; align-items:center; justify-content:center; background:#05080f; border:1px solid var(--border); border-radius:8px; overflow:hidden; }
  .modal-img-wrap img, .modal-img-wrap video { max-width:100%; max-height:100%; object-fit:contain; }
  .vid-badge { position:absolute; bottom:8px; left:8px; background:rgba(218,54,68,.92); color:#fff; font-weight:700; font-size:11px; padding:2px 7px; border-radius:5px; }
  .modal-side { width:460px; max-width:42vw; background:var(--panel); border:1px solid var(--border); border-radius:8px; padding:14px; display:flex; flex-direction:column; gap:10px; overflow:auto; }
  pre { margin:0; background:#080d16; border:1px solid var(--border); border-radius:6px; padding:10px; font-size:11.5px; line-height:1.45; overflow:auto; max-height:52vh; color:#cfe3ff; }
  .dropzone { border:1px dashed var(--border); border-radius:8px; padding:10px; font-size:12px; color:var(--muted); text-align:center; }
  .dropzone.over { border-color:var(--accent); color:var(--text); }
  .tabs { display:flex; flex-wrap:wrap; gap:6px; }
  .tab { font-size:11.5px; padding:4px 8px; border-radius:5px; background:#0e1624; border:1px solid var(--border); color:var(--muted); cursor:pointer; }
  .tab.active { color:#fff; border-color:var(--accent); background:#1c2d4a; }
</style>
</head>
<body>
<header>
  <div>
    <h1>TacSim 3D Design Review — <span id="sessName"></span></h1>
    <div class="sub" id="summaryLine"></div>
  </div>
  <div class="toolbar">
    <input id="filterInput" type="search" placeholder="Filter by location, modal, tag, room..." />
    <label class="btn">Inspect PNG Chunks<input id="pngPicker" type="file" accept=".png" style="display:none" /></label>
  </div>
</header>
<main>
  <div id="grid" class="grid"></div>
</main>
<div id="modalBg" class="modal-bg">
  <div class="modal-img-pane">
    <div style="display:flex;justify-content:space-between;align-items:center;gap:10px">
      <div id="modalTitle" style="font-weight:700;font-size:16px"></div>
      <div style="display:flex;gap:8px">
        <button class="btn" id="prevBtn">← Prev</button>
        <button class="btn" id="nextBtn">Next →</button>
        <button class="btn" id="closeBtn">Close [Esc]</button>
      </div>
    </div>
    <div class="modal-img-wrap">
      <img id="modalImg" alt="" />
      <video id="modalVideo" controls playsinline style="display:none"></video>
    </div>
  </div>
  <div class="modal-side">
    <div id="modalMeta" class="meta"></div>
    <div id="modalTags" class="tags"></div>
    <div id="dropzone" class="dropzone">Drop this PNG here (or click "Inspect PNG Chunks" above) to view full embedded <code>tacsim.*</code> PNG iTXt JSON chunks directly in browser.</div>
    <div id="chunkTabs" class="tabs"></div>
    <pre id="chunkView"></pre>
  </div>
</div>
<script>
const MANIFEST = {{manifestJson}};
document.getElementById('sessName').textContent = MANIFEST.sessionName || 'Session';
document.getElementById('summaryLine').textContent =
  `${MANIFEST.shots.length} screenshots in tutorial order · Updated ${MANIFEST.updatedAtUtc}`;

let filtered = MANIFEST.shots.slice();
let activeIdx = -1;
let loadedChunks = null;

function renderGrid() {
  const q = document.getElementById('filterInput').value.trim().toLowerCase();
  filtered = MANIFEST.shots.filter(s => {
    if (!q) return true;
    const hay = [s.fileName, s.inferredTitle, s.location, s.roomId, s.stage, ...(s.openModals||[]), ...(s.tags||[]), ...(s.panelFeedKeys||[])].join(' ').toLowerCase();
    return hay.includes(q);
  });
  const grid = document.getElementById('grid');
  grid.innerHTML = '';
  filtered.forEach((s, idx) => {
    const card = document.createElement('div');
    card.className = 'card';
    card.onclick = () => openShot(idx);
    const pillCls = s.memoryAttached ? 'ok' : 'ocr';
    const pillTxt = s.memoryAttached ? `${(s.panelFeedKeys||[]).length} panels` : 'OCR only';
    const isVideo = s.mediaKind === 'video' || (s.fileName && s.fileName.toLowerCase().endsWith('.mp4'));
    const thumbSrc = isVideo ? (s.posterFileName || '') : s.fileName;
    const durTxt = s.durationSeconds != null ? ` ${s.durationSeconds.toFixed(1)}s` : '';
    card.innerHTML = `
      <div class="thumb-wrap">
        ${thumbSrc ? `<img loading="lazy" src="${encodeURI(thumbSrc)}" alt="${escapeHtml(s.inferredTitle)}" />` : ''}
        <div class="seq">#${String(s.sequence).padStart(3,'0')}</div>
        ${isVideo ? `<div class="vid-badge">▶ VIDEO${durTxt}</div>` : ''}
        <div class="mem-pill ${pillCls}">${pillTxt}</div>
      </div>
      <div class="body">
        <div class="title">${escapeHtml(s.inferredTitle)}</div>
        <div class="meta">
          <span>${escapeHtml(s.location)}</span>
          ${s.roomId ? `<span>${escapeHtml(s.roomId)}</span>` : ''}
          <span>${s.width}×${s.height}</span>
        </div>
        <div class="tags">${(s.tags||[]).map(t => `<span class="tag">${escapeHtml(t)}</span>`).join('')}</div>
      </div>`;
    grid.appendChild(card);
  });
}

function openShot(idx) {
  if (idx < 0 || idx >= filtered.length) return;
  activeIdx = idx;
  loadedChunks = null;
  const s = filtered[idx];
  document.getElementById('modalTitle').textContent = `#${String(s.sequence).padStart(3,'0')} — ${s.inferredTitle}`;
  const isVideo = s.mediaKind === 'video' || (s.fileName && s.fileName.toLowerCase().endsWith('.mp4'));
  const imgEl = document.getElementById('modalImg');
  const vidEl = document.getElementById('modalVideo');
  if (isVideo) {
    imgEl.style.display = 'none';
    vidEl.style.display = 'block';
    vidEl.src = encodeURI(s.fileName);
    if (s.posterFileName) vidEl.poster = encodeURI(s.posterFileName);
  } else {
    vidEl.pause();
    vidEl.removeAttribute('src');
    vidEl.style.display = 'none';
    imgEl.style.display = 'block';
    imgEl.src = encodeURI(s.fileName);
  }
  document.getElementById('modalMeta').innerHTML =
    `<span><b>File:</b> ${escapeHtml(s.fileName)}</span>` +
    `<span><b>Location:</b> ${escapeHtml(s.location)}</span>` +
    (s.roomId ? `<span><b>Room:</b> ${escapeHtml(s.roomId)}</span>` : '') +
    (s.stage ? `<span><b>Stage:</b> ${escapeHtml(s.stage)}</span>` : '') +
    `<span><b>Chunks:</b> ${escapeHtml((s.chunksPresent||[]).join(', '))}</span>`;
  document.getElementById('modalTags').innerHTML = (s.tags||[]).map(t => `<span class="tag">${escapeHtml(t)}</span>`).join('');
  document.getElementById('chunkTabs').innerHTML = '';
  document.getElementById('chunkView').textContent = JSON.stringify(s, null, 2);
  document.getElementById('modalBg').classList.add('open');
}

async function parsePngItxtChunks(arrayBuffer) {
  const bytes = new Uint8Array(arrayBuffer);
  const view = new DataView(arrayBuffer);
  const dec = new TextDecoder('utf-8');
  const out = {};
  let pos = 8;
  while (pos + 12 <= bytes.length) {
    const len = view.getUint32(pos);
    const type = String.fromCharCode(bytes[pos+4], bytes[pos+5], bytes[pos+6], bytes[pos+7]);
    const data = bytes.subarray(pos + 8, pos + 8 + len);
    if (type === 'iTXt') {
      const kEnd = data.indexOf(0);
      if (kEnd > 0) {
        const key = String.fromCharCode(...data.subarray(0, kEnd));
        const comp = data[kEnd + 1];
        let p = kEnd + 3;
        while (p < data.length && data[p] !== 0) p++;
        p++;
        while (p < data.length && data[p] !== 0) p++;
        p++;
        let payload = data.subarray(p);
        if (comp === 1 && typeof DecompressionStream !== 'undefined') {
          const ds = new DecompressionStream('deflate');
          const writer = ds.writable.getWriter();
          writer.write(payload);
          writer.close();
          const buf = await new Response(ds.readable).arrayBuffer();
          out[key] = dec.decode(buf);
        } else {
          out[key] = dec.decode(payload);
        }
      }
    }
    pos += 12 + len;
    if (type === 'IEND') break;
  }
  return out;
}

async function showChunksFromFile(file) {
  const buf = await file.arrayBuffer();
  loadedChunks = await parsePngItxtChunks(buf);
  const keys = Object.keys(loadedChunks);
  const tabs = document.getElementById('chunkTabs');
  tabs.innerHTML = '';
  if (keys.length === 0) {
    document.getElementById('chunkView').textContent = 'No PNG iTXt chunks found in ' + file.name;
    return;
  }
  if (!document.getElementById('modalBg').classList.contains('open')) {
    document.getElementById('modalTitle').textContent = file.name;
    document.getElementById('modalImg').src = URL.createObjectURL(file);
    document.getElementById('modalBg').classList.add('open');
  }
  keys.forEach((k, i) => {
    const b = document.createElement('button');
    b.className = 'tab' + (i === 0 ? ' active' : '');
    b.textContent = k;
    b.onclick = () => {
      [...tabs.children].forEach(c => c.classList.remove('active'));
      b.classList.add('active');
      try { document.getElementById('chunkView').textContent = JSON.stringify(JSON.parse(loadedChunks[k]), null, 2); }
      catch { document.getElementById('chunkView').textContent = loadedChunks[k]; }
    };
    tabs.appendChild(b);
  });
  tabs.firstChild.click();
}

function escapeHtml(s) {
  return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
}

function closeModal() {
  const vidEl = document.getElementById('modalVideo');
  vidEl.pause();
  vidEl.removeAttribute('src');
  document.getElementById('modalBg').classList.remove('open');
}
document.getElementById('filterInput').oninput = renderGrid;
document.getElementById('closeBtn').onclick = closeModal;
document.getElementById('prevBtn').onclick = () => openShot(activeIdx - 1);
document.getElementById('nextBtn').onclick = () => openShot(activeIdx + 1);
document.getElementById('pngPicker').onchange = e => { if (e.target.files[0]) showChunksFromFile(e.target.files[0]); };
const dz = document.getElementById('dropzone');
dz.ondragover = e => { e.preventDefault(); dz.classList.add('over'); };
dz.ondragleave = () => dz.classList.remove('over');
dz.ondrop = e => { e.preventDefault(); dz.classList.remove('over'); if (e.dataTransfer.files[0]) showChunksFromFile(e.dataTransfer.files[0]); };
window.addEventListener('keydown', e => {
  if (!document.getElementById('modalBg').classList.contains('open')) return;
  if (e.key === 'Escape') closeModal();
  if (e.key === 'ArrowLeft') openShot(activeIdx - 1);
  if (e.key === 'ArrowRight') openShot(activeIdx + 1);
});
renderGrid();
</script>
</body>
</html>
""";
        AtomicFile.Write(IndexHtmlPath, html);
    }
}
