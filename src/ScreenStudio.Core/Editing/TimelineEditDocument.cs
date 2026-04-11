using System.Text.Json;

namespace ScreenStudio.Core.Editing;

public sealed class TimelineEditDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public double SourceDurationMs { get; init; }

    public List<TimelineSegment> Segments { get; init; } = new();

    public static string GetPath(string sessionDir) => Path.Combine(sessionDir, "timeline_edits.json");

    public static TimelineEditDocument CreateDefault(double sourceDurationMs)
    {
        if (sourceDurationMs <= 0)
            throw new InvalidDataException("Source duration must be positive.");

        return new TimelineEditDocument
        {
            SourceDurationMs = sourceDurationMs,
            Segments =
            [
                new TimelineSegment
                {
                    SourceStartMs = 0,
                    SourceEndMs = sourceDurationMs,
                    SpeedFactor = 1.0,
                }
            ],
        };
    }

    public static TimelineEditDocument LoadOrDefault(string sessionDir, double sourceDurationMs)
    {
        string path = GetPath(sessionDir);
        if (!File.Exists(path))
            return CreateDefault(sourceDurationMs);

        return Load(path);
    }

    public static TimelineEditDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<TimelineEditDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize timeline_edits.json.");

        return TimelineValidator.Normalize(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        var normalized = TimelineValidator.Normalize(this);
        File.WriteAllText(path, JsonSerializer.Serialize(normalized, JsonOptions));
    }

    public TimelineEditDocument TrimStart(double editedStartMs)
    {
        var timeline = TimelineValidator.Compile(this);
        var mapper = new TimelineMapper(timeline);
        editedStartMs = Clamp(editedStartMs, 0, timeline.EditedDurationMs);

        var segments = new List<TimelineSegment>();
        foreach (var segment in timeline.Segments)
        {
            if (segment.EditedEndMs <= editedStartMs)
                continue;

            if (segment.EditedStartMs >= editedStartMs)
            {
                segments.Add(ToSegment(segment));
                continue;
            }

            segments.Add(new TimelineSegment
            {
                SourceStartMs = mapper.MapEditedToSource(editedStartMs),
                SourceEndMs = segment.SourceEndMs,
                SpeedFactor = segment.SpeedFactor,
            });
        }

        return CreateEditedCopy(segments);
    }

    public TimelineEditDocument TrimEnd(double editedEndMs)
    {
        var timeline = TimelineValidator.Compile(this);
        var mapper = new TimelineMapper(timeline);
        editedEndMs = Clamp(editedEndMs, 0, timeline.EditedDurationMs);

        var segments = new List<TimelineSegment>();
        foreach (var segment in timeline.Segments)
        {
            if (segment.EditedStartMs >= editedEndMs)
                break;

            if (segment.EditedEndMs <= editedEndMs)
            {
                segments.Add(ToSegment(segment));
                continue;
            }

            segments.Add(new TimelineSegment
            {
                SourceStartMs = segment.SourceStartMs,
                SourceEndMs = mapper.MapEditedToSource(editedEndMs),
                SpeedFactor = segment.SpeedFactor,
            });
            break;
        }

        return CreateEditedCopy(segments);
    }

    public TimelineEditDocument CutSelection(double editedStartMs, double editedEndMs)
    {
        var timeline = TimelineValidator.Compile(this);
        var mapper = new TimelineMapper(timeline);
        (editedStartMs, editedEndMs) = NormalizeRange(editedStartMs, editedEndMs, timeline.EditedDurationMs);

        if (editedEndMs - editedStartMs <= 0.0001)
            return TimelineValidator.Normalize(this);

        var segments = new List<TimelineSegment>();
        foreach (var segment in timeline.Segments)
        {
            if (segment.EditedEndMs <= editedStartMs || segment.EditedStartMs >= editedEndMs)
            {
                segments.Add(ToSegment(segment));
                continue;
            }

            if (editedStartMs > segment.EditedStartMs)
            {
                segments.Add(new TimelineSegment
                {
                    SourceStartMs = segment.SourceStartMs,
                    SourceEndMs = mapper.MapEditedToSource(editedStartMs),
                    SpeedFactor = segment.SpeedFactor,
                });
            }

            if (editedEndMs < segment.EditedEndMs)
            {
                segments.Add(new TimelineSegment
                {
                    SourceStartMs = mapper.MapEditedToSource(editedEndMs),
                    SourceEndMs = segment.SourceEndMs,
                    SpeedFactor = segment.SpeedFactor,
                });
            }
        }

        return CreateEditedCopy(segments);
    }

    public TimelineEditDocument ApplySpeed(double editedStartMs, double editedEndMs, double speedFactor)
    {
        var timeline = TimelineValidator.Compile(this);
        var mapper = new TimelineMapper(timeline);
        (editedStartMs, editedEndMs) = NormalizeRange(editedStartMs, editedEndMs, timeline.EditedDurationMs);

        if (editedEndMs - editedStartMs <= 0.0001)
            return TimelineValidator.Normalize(this);

        var segments = new List<TimelineSegment>();
        foreach (var segment in timeline.Segments)
        {
            if (segment.EditedEndMs <= editedStartMs || segment.EditedStartMs >= editedEndMs)
            {
                segments.Add(ToSegment(segment));
                continue;
            }

            if (editedStartMs > segment.EditedStartMs)
            {
                segments.Add(new TimelineSegment
                {
                    SourceStartMs = segment.SourceStartMs,
                    SourceEndMs = mapper.MapEditedToSource(editedStartMs),
                    SpeedFactor = segment.SpeedFactor,
                });
            }

            double overlapEditedStart = Math.Max(editedStartMs, segment.EditedStartMs);
            double overlapEditedEnd = Math.Min(editedEndMs, segment.EditedEndMs);
            segments.Add(new TimelineSegment
            {
                SourceStartMs = mapper.MapEditedToSource(overlapEditedStart),
                SourceEndMs = mapper.MapEditedToSource(overlapEditedEnd),
                SpeedFactor = speedFactor,
            });

            if (editedEndMs < segment.EditedEndMs)
            {
                segments.Add(new TimelineSegment
                {
                    SourceStartMs = mapper.MapEditedToSource(editedEndMs),
                    SourceEndMs = segment.SourceEndMs,
                    SpeedFactor = segment.SpeedFactor,
                });
            }
        }

        return CreateEditedCopy(segments);
    }

    public TimelineEditDocument Reset() => CreateDefault(SourceDurationMs);

    private TimelineEditDocument CreateEditedCopy(List<TimelineSegment> segments)
    {
        if (segments.Count == 0)
            throw new InvalidOperationException("Edit operation would produce an empty timeline.");

        return TimelineValidator.Normalize(new TimelineEditDocument
        {
            SchemaVersion = SchemaVersion,
            SourceDurationMs = SourceDurationMs,
            Segments = segments,
        });
    }

    private static TimelineSegment ToSegment(CompiledTimelineSegment segment) => new()
    {
        SourceStartMs = segment.SourceStartMs,
        SourceEndMs = segment.SourceEndMs,
        SpeedFactor = segment.SpeedFactor,
    };

    private static (double Start, double End) NormalizeRange(double startMs, double endMs, double maxMs)
    {
        startMs = Clamp(startMs, 0, maxMs);
        endMs = Clamp(endMs, 0, maxMs);
        return startMs <= endMs ? (startMs, endMs) : (endMs, startMs);
    }

    private static double Clamp(double value, double min, double max) => Math.Min(max, Math.Max(min, value));
}
