namespace Parley.Desktop.Chat.Presentation;

internal static class AgentGraphLayout
{
    internal const double ColumnWidth = 260;
    internal const double RowHeight = 88;

    internal static IReadOnlyDictionary<string, (double X, double Y)> Layout(IReadOnlyList<AgentNode> nodes)
    {
        var children = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var roots = new List<string>();
        var known = nodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];
            if (node.ParentId is { } parent && known.Contains(parent))
            {
                if (!children.TryGetValue(parent, out var list))
                {
                    list = [];
                    children[parent] = list;
                }

                list.Add(node.Id);
            }
            else
            {
                roots.Add(node.Id);
            }
        }

        var result = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        var nextRow = 0d;
        for (var index = 0; index < roots.Count; index++)
        {
            Place(roots[index], 0);
        }

        return result;

        double Place(string id, int depth)
        {
            double row;
            if (children.TryGetValue(id, out var list) && list.Count > 0)
            {
                var first = 0d;
                var last = 0d;
                for (var index = 0; index < list.Count; index++)
                {
                    var childRow = Place(list[index], depth + 1);
                    first = index == 0 ? childRow : first;
                    last = childRow;
                }

                row = (first + last) / 2;
            }
            else
            {
                row = nextRow;
                nextRow += 1;
            }

            result[id] = (depth * ColumnWidth, row * RowHeight);
            return row;
        }
    }
}
