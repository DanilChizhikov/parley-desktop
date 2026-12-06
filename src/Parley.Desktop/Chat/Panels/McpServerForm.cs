using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Panels;

internal sealed class McpServerForm : Border
{
    private readonly TextBox _name = new() { PlaceholderText = "my-server" };
    private readonly ComboBox _transport = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _address = new();
    private readonly TextBox _arguments = new() { PlaceholderText = "-y @modelcontextprotocol/server-everything" };
    private readonly TextBlock _argumentsHint = Typography.Text(UiText.Get("McpArgumentsHint"), "caption");
    private readonly TextBlock _variablesTitle = Typography.Text(string.Empty, "label");
    private readonly StackPanel _variables = new() { Spacing = 6 };
    private readonly CheckBox _newChats = new() { IsChecked = true };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly List<(TextBox Name, TextBox Value, ToggleButton Secret, string? Reference)> _rows = [];
    private readonly IReadOnlyCollection<string> _otherNames;
    private readonly TextBlock _addressLabel = Typography.Text(UiText.Get("McpCommand"), "label");

    internal string? Previous { get; }

    internal event Action<McpServerDraft>? Saved;
    internal event Action? Cancelled;

    internal McpServerForm(McpServerDraft? draft, IReadOnlyCollection<string> otherNames)
    {
        Previous = draft?.Name;
        _otherNames = otherNames;
        _transport.ItemsSource = new[] { UiText.Get("McpRunsLocal"), UiText.Get("McpRunsRemote") };
        _transport.SelectedIndex = draft?.Remote == true ? 1 : 0;
        _name.Text = draft?.Name;
        _address.Text = draft?.Address;
        _arguments.Text = draft?.Arguments;
        _newChats.Content = UiText.Get("McpEnableInNewChats");
        _newChats.IsChecked = draft?.EnableInNewChats ?? true;
        _error.Classes.Add("danger");
        _error.Classes.Add("small");
        var title = Typography.Text(UiText.Get(draft is null ? "McpNewServer" : "McpEditServer"), "heading");
        if (draft is not null)
        {
            title.Text = UiText.Format("McpEditServer", draft.Name);
        }

        var add = new Button { Content = UiText.Get("McpAddVariable") };
        add.Classes.Add("small");
        add.Classes.Add("quiet");
        add.Click += (_, _) => AddRow(new McpVariable(string.Empty, string.Empty, false));
        var variablesHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _variablesTitle, add } };
        Grid.SetColumn(add, 1);
        var cancel = new Button { Content = UiText.Get("CancelAction") };
        cancel.Classes.Add("quiet");
        cancel.Click += (_, _) => Cancelled?.Invoke();
        var save = new Button { Content = UiText.Get("Save") };
        save.Classes.Add("primary");
        save.Click += (_, _) => Submit();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } };
        Child = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                title, Field("McpServerName", _name), Field("McpRunsAs", _transport), AddressField(),
                _arguments, _argumentsHint, variablesHeader, _variables, _newChats, _error, actions
            }
        };
        Classes.Add("card");
        var variables = draft?.Variables ?? [];
        for (var index = 0; index < variables.Count; index++)
        {
            AddRow(variables[index]);
        }

        _transport.SelectionChanged += (_, _) => UpdateTransport();
        UpdateTransport();
    }

    private static Control Field(string resource, Control input)
    {
        var label = Typography.Text(UiText.Get(resource), "label");
        if (input is TextBox box)
        {
            box.Classes.Add("compact");
        }

        return new StackPanel { Spacing = 4, Children = { label, input } };
    }

    private Control AddressField()
    {
        _address.Classes.Add("compact");
        return new StackPanel { Spacing = 4, Children = { _addressLabel, _address } };
    }

    private void UpdateTransport()
    {
        var remote = _transport.SelectedIndex == 1;
        _address.PlaceholderText = remote ? "https://example.com/mcp" : "npx";
        _addressLabel.Text = UiText.Get(remote ? "McpUrl" : "McpCommand");

        _arguments.IsVisible = !remote;
        _argumentsHint.IsVisible = !remote;
        _variablesTitle.Text = UiText.Get(remote ? "McpHeaders" : "McpEnvironment");
    }

    private void AddRow(McpVariable variable)
    {
        var name = new TextBox { Text = variable.Name, PlaceholderText = _transport.SelectedIndex == 1 ? "Header-Name" : "NAME" };
        name.Classes.Add("compact");
        name.Classes.Add("mono");
        var value = new TextBox { Text = variable.Value, PlaceholderText = variable.SecretReference is null ? UiText.Get("McpValue") : UiText.Get("McpStoredSecret") };
        value.Classes.Add("compact");
        var secret = new ToggleButton { Content = new LineIcon { Data = IconGeometry.Key, Width = 14, Height = 14 }, IsChecked = variable.Secret };
        secret.Classes.Add("quiet");
        secret.Classes.Add("icon");
        secret.Classes.Add("compact");
        LineIcon.Label(secret, UiText.Get("McpSecretToggle"));
        value.PasswordChar = variable.Secret ? '●' : default;
        secret.IsCheckedChanged += (_, _) => value.PasswordChar = secret.IsChecked == true ? '●' : default;
        name.TextChanged += (_, _) =>
        {
            if (McpServerValidation.IsCredential(name.Text ?? string.Empty))
            {
                secret.IsChecked = true;
            }
        };
        var remove = LineIcon.CompactButton(IconGeometry.Close, UiText.Get("Remove"));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*,Auto,Auto"), ColumnSpacing = 4, Children = { name, value, secret, remove } };
        Grid.SetColumn(value, 1);
        Grid.SetColumn(secret, 2);
        Grid.SetColumn(remove, 3);
        var entry = (name, value, secret, variable.SecretReference);
        remove.Click += (_, _) =>
        {
            _rows.Remove(entry);
            _variables.Children.Remove(row);
        };
        _rows.Add(entry);
        _variables.Children.Add(row);
    }

    private static McpVariable ReadRow((TextBox Name, TextBox Value, ToggleButton Secret, string? Reference) row)
    {
        var secret = row.Secret.IsChecked == true;
        var value = row.Value.Text ?? string.Empty;
        var name = row.Name.Text?.Trim() ?? string.Empty;
        return new McpVariable(name, value, secret) { SecretReference = secret && value.Length == 0 ? row.Reference : null };
    }

    private void Submit()
    {
        var variables = _rows.Select(ReadRow).ToArray();
        var draft = new McpServerDraft(_name.Text?.Trim() ?? string.Empty, _transport.SelectedIndex == 1, _address.Text?.Trim() ?? string.Empty)
        {
            Arguments = _arguments.Text ?? string.Empty, Variables = variables, EnableInNewChats = _newChats.IsChecked == true
        };
        var others = _otherNames.Where(name => name != Previous).ToArray();
        if (McpServerValidation.Validate(draft, others) is { } problem)
        {
            _error.Text = UiText.Get(problem);
            _error.IsVisible = true;
            return;
        }

        var missing = variables.FirstOrDefault(variable => variable.Secret && variable.SecretReference is null && variable.Value.Length == 0);
        if (missing is not null)
        {
            _error.Text = UiText.Format("McpSecretRequired", missing.Name);
            _error.IsVisible = true;
            return;
        }

        _error.IsVisible = false;
        Saved?.Invoke(draft);
    }
}
