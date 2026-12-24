namespace Parley.Desktop.Files.Usages;

internal sealed class UsageIndex(IReadOnlyDictionary<string, UsageDocument> documents, IReadOnlyList<UsageSymbol> symbols)
{
    internal UsageDocument? Document(string path) => documents.TryGetValue(path, out var document) ? document : null;

    internal UsageSymbol? Symbol(int id) => id >= 0 && id < symbols.Count ? symbols[id] : null;

    internal UsageSymbol? Find(string path, int offset)
    {
        var binding = Binding(path, offset);
        return binding is { } result ? Symbol(result.SymbolId) : null;
    }

    internal UsageBinding? Binding(string path, int offset)
    {
        var document = Document(path);
        if (document is null)
        {
            return null;
        }

        var bindings = document.Bindings;
        var low = 0;
        var high = bindings.Count - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var binding = bindings[middle];
            if (offset < binding.Location.Offset)
            {
                high = middle - 1;
            }
            else if (offset >= binding.Location.Offset + binding.Location.Length)
            {
                low = middle + 1;
            }
            else
            {
                return binding;
            }
        }

        return null;
    }
}
