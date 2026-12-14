namespace Parley.Desktop.Chat.Presentation;

internal static class AgentGraphBuilder
{
    internal const string MainId = "main";
    private const int ActivityLimit = 100;

    internal static IReadOnlyList<AgentNode> Build(IReadOnlyList<ChatLine> lines, (string Title, bool Running) main)
    {
        var nodes = new List<AgentNode>();
        var mainActivity = new List<ChatLine>();
        var subagents = 0;
        Collect(lines, (MainId, mainActivity), nodes);
        for (var index = 0; index < nodes.Count; index++)
        {
            subagents += nodes[index].ParentId == MainId ? 1 : 0;
        }

        var tools = mainActivity.Count(line => line.Tool is not null);
        var root = new AgentNode(MainId, null, main.Title)
        {
            Status = main.Running ? ToolRunStatus.Running : ToolRunStatus.Done,
            Activity = Recent(mainActivity), ToolCalls = tools,
            LastTool = mainActivity.LastOrDefault(line => line.Tool is not null)?.Tool?.Name, Type = subagents.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        nodes.Insert(0, root);
        return nodes;
    }

    private static void Collect(IReadOnlyList<ChatLine> lines, (string Parent, List<ChatLine> Activity) owner, List<AgentNode> nodes)
    {
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            owner.Activity.Add(line);
            if (line.Tool is not { } call || ToolClassifier.Classify(call.Name) != ToolKind.Agent)
            {
                continue;
            }

            var input = ToolArguments.Parse(call.Arguments.ToString());
            var type = input?.Text("subagent_type") ?? call.Name;
            var description = input?.Text("description") ?? type;
            var activity = new List<ChatLine>();
            var position = nodes.Count;
            nodes.Add(new AgentNode(call.Id, owner.Parent, $"{type}: {description}"));
            Collect(call.Children, (call.Id, activity), nodes);
            nodes[position] = nodes[position] with
            {
                Type = type, Status = call.Status, Prompt = input?.Text("prompt"), Result = call.Result,
                Activity = Recent(activity), ToolCalls = activity.Count(item => item.Tool is not null),
                LastTool = activity.LastOrDefault(item => item.Tool is not null)?.Tool?.Name
            };
        }
    }

    private static IReadOnlyList<ChatLine> Recent(List<ChatLine> activity) =>
        activity.Count <= ActivityLimit ? activity : activity.GetRange(activity.Count - ActivityLimit, ActivityLimit);
}
