using System.Text;
using Parley.Desktop.Workspace;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Parley.Desktop.Configuration;

internal static class RolePresetMarkdown
{
    private const string SkillDirectoryToken = "${CLAUDE_SKILL_DIR}";

    internal static RolePreset? Read(string markdown, string directory)
    {
        using var document = new StringReader(markdown);
        if (document.ReadLine()?.TrimStart('\uFEFF').TrimEnd() != "---")
        {
            return null;
        }

        var header = new StringBuilder();
        for (var line = document.ReadLine(); line is not null; line = document.ReadLine())
        {
            if (line.TrimEnd() == "---")
            {
                var instructions = document.ReadToEnd().Trim();
                return ReadHeader(header.ToString(), instructions, directory);
            }

            header.AppendLine(line);
        }

        throw new FormatException("Role front matter is missing its closing delimiter.");
    }

    private static RolePreset? ReadHeader(string header, string instructions, string directory)
    {
        using var input = new StringReader(header);
        var parser = new Parser(input);
        parser.Consume<StreamStart>();
        if (parser.Accept<StreamEnd>(out _))
        {
            return null;
        }

        parser.Consume<DocumentStart>();
        parser.Consume<MappingStart>();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var targets = new List<string>();
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            var field = parser.Consume<Scalar>().Value;
            switch (field)
            {
                case "name" or "description" or "preferred_provider" or "model" or "handoff_mode":
                    var value = parser.Consume<Scalar>().Value.Trim();
                    if (!values.TryAdd(field, value))
                    {
                        throw new FormatException("A role property occurs more than once.");
                    }
                    break;
                case "allowed_targets":
                    if (!values.TryAdd(field, string.Empty))
                    {
                        throw new FormatException("A role property occurs more than once.");
                    }

                    ReadTargets(parser, targets);
                    break;
                default:
                    parser.SkipThisAndNestedEvents();
                    break;
            }
        }

        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();
        if (!values.ContainsKey("preferred_provider") && !values.ContainsKey("model")
            && !values.ContainsKey("handoff_mode") && !values.ContainsKey("allowed_targets"))
        {
            return null;
        }

        var name = values.GetValueOrDefault("name");
        var provider = values.GetValueOrDefault("preferred_provider");
        var model = values.GetValueOrDefault("model");
        if (!IsValidName(name) || string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model) || instructions.Length == 0)
        {
            throw new FormatException("A role requires a name, preferred provider, model, and instructions.");
        }

        var description = values.GetValueOrDefault("description", string.Empty);
        var body = instructions.Replace(SkillDirectoryToken, directory, StringComparison.Ordinal);
        var mode = values.GetValueOrDefault("handoff_mode") switch
        {
            null or "ask_approval" => RoleHandoffMode.AskApproval,
            "auto" => RoleHandoffMode.Auto,
            _ => throw new FormatException("Unrecognized role handoff mode.")
        };
        return new RolePreset(name!, description, body)
        {
            PreferredProvider = provider,
            Model = model,
            HandoffMode = mode,
            AllowedTargets = targets.ToArray()
        };
    }

    private static void ReadTargets(IParser parser, List<string> targets)
    {
        parser.Consume<SequenceStart>();
        while (!parser.TryConsume<SequenceEnd>(out _))
        {
            var value = parser.Consume<Scalar>().Value.Trim();
            var name = value.StartsWith("skill:", StringComparison.Ordinal) ? value[6..] : value;
            if (!IsValidName(name))
            {
                throw new FormatException("Invalid handoff target name.");
            }

            if (!targets.Contains(name, StringComparer.Ordinal))
            {
                targets.Add(name);
            }
        }
    }

    private static bool IsValidName(string? value)
    {
        if (value is not { Length: > 0 and <= 64 })
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            {
                return false;
            }
        }

        return value[0] != '-' && value[^1] != '-';
    }
}
