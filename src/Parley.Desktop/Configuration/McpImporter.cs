using Parley.Core;

namespace Parley.Desktop.Configuration;

internal sealed class McpImporter(ConfigurationLibrary library, ISecretStore secrets)
{
    internal async Task SaveAsync(string snapshot, IReadOnlyList<McpServerDraft> selected, CancellationToken token)
    {
        var created = new List<string>();
        var drafts = new McpServerDraft[selected.Count];
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            for (var index = 0; index < selected.Count; index++)
            {
                var draft = selected[index];
                if (McpServerValidation.Validate(draft, names) is not null)
                {
                    throw new InvalidDataException();
                }

                names.Add(draft.Name);
                var variables = new McpVariable[draft.Variables.Count];
                for (var position = 0; position < variables.Length; position++)
                {
                    var variable = draft.Variables[position];
                    var key = "mcp/" + Guid.NewGuid().ToString("N");
                    created.Add(key);
                    await secrets.SetAsync(key, variable.Value, token);
                    variables[position] = variable with { Value = string.Empty, Secret = true, SecretReference = key };
                }

                drafts[index] = draft with { Variables = variables };
            }

            var merged = McpServerDocument.Merge(snapshot, drafts);
            token.ThrowIfCancellationRequested();
            library.SaveServers(merged, snapshot);
        }
        catch
        {
            List<Exception>? failures = null;
            for (var index = 0; index < created.Count; index++)
            {
                try
                {
                    await secrets.DeleteAsync(created[index], CancellationToken.None);
                }
                catch (Exception failure)
                {
                    (failures ??= []).Add(failure);
                }
            }

            if (failures is not null)
            {
                throw new AggregateException(failures);
            }

            throw;
        }
    }
}
