using System.Text.Json;

namespace Parley.Desktop.Chat.UnityDiagnostics;

internal static class UnityDiagnosticScript
{
    internal static string Identity(string root, int pid)
    {
        var assets = Path.Combine(root, "Assets");
        var path = JsonSerializer.Serialize(assets);
        return FormattableString.Invariant($$"""
            using (var process = System.Diagnostics.Process.GetCurrentProcess())
            {
                var dataPath = UnityEngine.Application.dataPath.Replace('/', System.IO.Path.DirectorySeparatorChar);
                if (process.Id != {{pid}} || !System.String.Equals(dataPath, {{path}}, System.StringComparison.Ordinal))
                    throw new System.InvalidOperationException("Editor identity changed.");
                return new { dataPath, pid = process.Id, startTicks = process.StartTime.ToUniversalTime().Ticks };
            }
            """);
    }

    internal static string Build(UnityEditorTarget target, UnityDiagnosticCall call)
    {
        var assets = Path.Combine(target.Root, "Assets");
        var path = JsonSerializer.Serialize(assets);
        var body = call.Name switch
        {
            UnityDiagnosticTools.Status => StatusBody,
            UnityDiagnosticTools.Performance => PerformanceBody,
            UnityDiagnosticTools.Profiler => ProfilerBody(call),
            UnityDiagnosticTools.Play => PlayBody(true),
            UnityDiagnosticTools.Stop => PlayBody(false),
            _ => throw new ArgumentException("Unsupported Unity diagnostic.", nameof(call))
        };
        return FormattableString.Invariant($$"""
            using (var process = System.Diagnostics.Process.GetCurrentProcess())
            {
                var dataPath = UnityEngine.Application.dataPath.Replace('/', System.IO.Path.DirectorySeparatorChar);
                if (process.Id != {{target.Pid}} || process.StartTime.ToUniversalTime().Ticks != {{target.StartTicks}}L ||
                    !System.String.Equals(dataPath, {{path}}, System.StringComparison.Ordinal))
                    throw new System.InvalidOperationException("Editor identity changed.");
                {{body}}
            }
            """);
    }

    private const string StatusBody = """
        return new { playing = UnityEditor.EditorApplication.isPlaying, paused = UnityEditor.EditorApplication.isPaused,
            playingOrWillChangePlayMode = UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode,
            compiling = UnityEditor.EditorApplication.isCompiling, updating = UnityEditor.EditorApplication.isUpdating,
            firstFrame = UnityEditorInternal.ProfilerDriver.firstFrameIndex, lastFrame = UnityEditorInternal.ProfilerDriver.lastFrameIndex };
        """;

    private const string PerformanceBody = """
        var elapsed = UnityEngine.Time.unscaledDeltaTime;
        var playing = UnityEditor.EditorApplication.isPlaying;
        return new { playing, unscaledFrameMilliseconds = playing && elapsed > 0 && !float.IsNaN(elapsed) && !float.IsInfinity(elapsed)
            ? (double?)(elapsed * 1000.0) : null,
            allocatedBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(),
            reservedBytes = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong(),
            unusedReservedBytes = UnityEngine.Profiling.Profiler.GetTotalUnusedReservedMemoryLong(),
            monoUsedBytes = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() };
        """;

    private static string PlayBody(bool play)
    {
        var requested = play ? "true" : "false";
        return $$"""
            if (UnityEditor.EditorApplication.isCompiling || UnityEditor.EditorApplication.isUpdating)
                throw new System.InvalidOperationException("Editor is compiling or updating.");
            UnityEditor.EditorApplication.isPlaying = {{requested}};
            return new { requestedPlaying = {{requested}}, playing = UnityEditor.EditorApplication.isPlaying,
                playingOrWillChangePlayMode = UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode };
            """;
    }

    private static string ProfilerBody(UnityDiagnosticCall call) => FormattableString.Invariant($$"""
        var first = UnityEditorInternal.ProfilerDriver.firstFrameIndex;
        var last = UnityEditorInternal.ProfilerDriver.lastFrameIndex;
        if ({{call.Frame}} < first || {{call.Frame}} > last)
            throw new System.InvalidOperationException("Profiler frame is unavailable.");
        using (var frame = UnityEditorInternal.ProfilerDriver.GetRawFrameDataView({{call.Frame}}, {{call.Thread}}))
        {
            if (!frame.valid)
                throw new System.InvalidOperationException("Profiler thread is unavailable.");
            var total = frame.sampleCount;
            var examined = System.Math.Min(total, 2048);
            var samples = new System.Collections.Generic.List<System.Tuple<int, float>>(examined);
            for (var i = 0; i < examined; i++)
            {
                var duration = frame.GetSampleTimeMs(i);
                if (!float.IsNaN(duration) && !float.IsInfinity(duration) && duration >= 0)
                    samples.Add(System.Tuple.Create(i, duration));
            }
            samples.Sort((a, b) => b.Item2.CompareTo(a.Item2));
            var result = new System.Collections.Generic.List<object>();
            for (var i = 0; i < System.Math.Min(samples.Count, {{call.Limit}}); i++)
            {
                var sample = samples[i];
                var name = frame.GetSampleName(sample.Item1) ?? "";
                if (name.Length > 160) name = name.Substring(0, 160);
                result.Add(new { index = sample.Item1, name, inclusiveMilliseconds = sample.Item2 });
            }
            return new { frame = {{call.Frame}}, thread = {{call.Thread}}, sampleCount = total,
                examinedSamples = examined, truncated = total > examined, samples = result };
        }
        """);
}
