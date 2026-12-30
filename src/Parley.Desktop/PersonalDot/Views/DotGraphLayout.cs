using Avalonia;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotGraphLayout
{
    internal const double NodeWidth = 188;
    internal const double NodeHeight = 80;
    internal const double NormalMinimumZoom = 0.15;
    internal const double MaximumZoom = 2.5;
    private const double ColumnStep = 232;
    private const double RowStep = 106;
    private const double Margin = 20;

    private readonly Dictionary<string, Point> _positions = new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, Point> Positions => _positions;
    internal Point? RootPosition { get; private set; }

    internal void Update(IReadOnlyList<DotTaskReport> tasks, bool hasReportedRoot = false)
    {
        var byId = tasks.ToDictionary(task => task.TaskId, StringComparer.Ordinal);
        foreach (var key in _positions.Keys.Where(key => !byId.ContainsKey(key)).ToArray())
            _positions.Remove(key);
        if (tasks.Count == 0)
        {
            RootPosition = hasReportedRoot ? RootPosition ?? new Point(Margin, Margin) : null;
            return;
        }

        var levels = new Dictionary<string, int>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var search = new LevelSearch(levels, visiting);
        var columns = new SortedDictionary<int, List<string>>();
        for (var index = 0; index < tasks.Count; index++)
        {
            var task = tasks[index];
            var level = Level(task.TaskId, byId, search);
            if (!columns.TryGetValue(level, out var column))
            {
                column = [];
                columns.Add(level, column);
            }
            column.Add(task.TaskId);
        }

        var tallest = columns.Values.Max(column => column.Count);
        RootPosition ??= new Point(Margin, Margin + (tallest - 1) * RowStep / 2);
        foreach (var (level, column) in columns)
        {
            var firstY = Margin + (tallest - column.Count) * RowStep / 2;
            for (var index = 0; index < column.Count; index++)
            {
                var id = column[index];
                if (_positions.ContainsKey(id))
                    continue;
                var position = new Point(Margin + level * ColumnStep, firstY + index * RowStep);
                while (Overlaps(position))
                    position = new Point(position.X, position.Y + RowStep);
                _positions.Add(id, position);
            }
        }
    }

    internal bool TryGetPosition(string? id, out Point position)
    {
        if (id is not null)
            return _positions.TryGetValue(id, out position);
        position = RootPosition.GetValueOrDefault();
        return RootPosition.HasValue;
    }

    internal void Move(string id, Point point)
    {
        if (_positions.ContainsKey(id) && double.IsFinite(point.X) && double.IsFinite(point.Y))
            _positions[id] = Clamp(point);
    }

    internal void MoveRoot(Point point)
    {
        if (RootPosition.HasValue && double.IsFinite(point.X) && double.IsFinite(point.Y))
            RootPosition = Clamp(point);
    }

    internal void Reset(IReadOnlyList<DotTaskReport> tasks, bool hasReportedRoot = false)
    {
        _positions.Clear();
        RootPosition = null;
        Update(tasks, hasReportedRoot);
    }

    internal (double Scale, Vector Pan) FitView(Size viewport)
    {
        var positions = RootPosition is { } root ? _positions.Values.Append(root) : _positions.Values.AsEnumerable();
        return FitPoints(positions, viewport);
    }

    internal static (double Scale, Vector Pan) Fit(IReadOnlyDictionary<string, Point> positions, Size viewport) =>
        FitPoints(positions.Values, viewport);

    internal static double ZoomScale(double current, double factor, double fitScale)
    {
        var minimum = Math.Min(NormalMinimumZoom, Math.Min(current, fitScale));
        return Math.Clamp(current * factor, minimum, MaximumZoom);
    }

    private static (double Scale, Vector Pan) FitPoints(IEnumerable<Point> positions, Size viewport)
    {
        if (!double.IsFinite(viewport.Width) || !double.IsFinite(viewport.Height) || viewport.Width <= 0 || viewport.Height <= 0)
            return (1, default);
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        foreach (var point in positions)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }
        if (!double.IsFinite(minX))
            return (1, default);
        var width = maxX - minX + NodeWidth;
        var height = maxY - minY + NodeHeight;
        var availableWidth = viewport.Width - Math.Min(32, viewport.Width / 2);
        var availableHeight = viewport.Height - Math.Min(32, viewport.Height / 2);
        var scale = Math.Clamp(Math.Min(availableWidth / width, availableHeight / height), double.Epsilon, 1.35);
        return (scale, new Vector((viewport.Width - width * scale) / 2 - minX * scale, (viewport.Height - height * scale) / 2 - minY * scale));
    }

    private bool Overlaps(Point position)
    {
        if (RootPosition is { } root && Overlap(root, position))
            return true;
        return _positions.Values.Any(existing => Overlap(existing, position));
    }

    private static bool Overlap(Point left, Point right) =>
        Math.Abs(left.X - right.X) < NodeWidth + 12 && Math.Abs(left.Y - right.Y) < NodeHeight + 12;

    private static Point Clamp(Point point) => new(Math.Clamp(point.X, -20000, 20000), Math.Clamp(point.Y, -20000, 20000));

    private static int Level(string id, IReadOnlyDictionary<string, DotTaskReport> tasks, LevelSearch search)
    {
        if (search.Levels.TryGetValue(id, out var result))
            return result;
        if (!tasks.TryGetValue(id, out var task) || !search.Visiting.Add(id))
            return 0;
        var level = 1;
        for (var index = 0; index < task.DependsOn.Count; index++)
        {
            var dependency = task.DependsOn[index];
            if (tasks.ContainsKey(dependency))
                level = Math.Max(level, 1 + Level(dependency, tasks, search));
        }
        search.Visiting.Remove(id);
        search.Levels.Add(id, level);
        return level;
    }

    private sealed record LevelSearch(Dictionary<string, int> Levels, HashSet<string> Visiting);
}
