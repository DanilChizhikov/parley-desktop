using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Configuration;

internal sealed class McpLibraryEditor : StackPanel
{
    private readonly ComboBox _servers = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _name = new();
    private readonly ComboBox _transport = new() { ItemsSource = new[] { "stdio", "HTTP" }, SelectedIndex = 0 };
    private readonly TextBox _address = new();
    private readonly TextBox _arguments = new() { AcceptsReturn = true, MinHeight = 48 };
    private readonly TextBox _variables = new() { AcceptsReturn = true, MinHeight = 68 };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _remove = new();
    private readonly TextBox _json;
    private readonly ConfigurationLibrary _library;
    private string[] _names = [];

    internal event EventHandler? Saved;

    internal McpLibraryEditor(TextBox json, ConfigurationLibrary library)
    {
        _json = json;
        _library = library;
        Spacing = 7;
        _error.Classes.Add("danger");
        _servers.PlaceholderText = UiText.Get("McpServers");
        AutomationProperties.SetName(_servers, _servers.PlaceholderText);
        _name.PlaceholderText = UiText.Get("McpServerName");
        AutomationProperties.SetName(_name, _name.PlaceholderText);
        AutomationProperties.SetName(_transport, UiText.Get("McpTransport"));
        _arguments.PlaceholderText = UiText.Get("McpArguments");
        AutomationProperties.SetName(_arguments, _arguments.PlaceholderText);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        var add = new Button { Content = UiText.Get("AddMcpServer") };
        add.Click += (_, _) => { _servers.SelectedIndex = -1; ReadSelected(); _name.Focus(); };
        Grid.SetColumn(add, 1);
        top.Children.Add(_servers);
        top.Children.Add(add);
        var save = new Button { Content = UiText.Get("Save") };
        save.Classes.Add("primary");
        save.Click += (_, _) => Write(remove: false);
        _remove.Content = UiText.Get("RemoveMcpServer");
        _remove.Classes.Add("quiet");
        _remove.Classes.Add("danger");
        _remove.Click += (_, _) => Write(remove: true);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 5, Children = { _remove, save } };
        Children.Add(top);
        Children.Add(_name);
        Children.Add(_transport);
        Children.Add(_address);
        Children.Add(_arguments);
        Children.Add(_variables);
        Children.Add(_error);
        Children.Add(actions);
        _servers.SelectionChanged += (_, _) => ReadSelected();
        _transport.SelectionChanged += (_, _) => UpdateTransport();
        _json.LostFocus += (_, _) => RefreshNames(_servers.SelectedItem as string);
        RefreshNames(null);
    }

    internal void Reload() => RefreshNames(null);

    private JObject Document() => JObject.Parse(_json.Text ?? "{\"mcpServers\":{}}");

    private void RefreshNames(string? selected)
    {
        JObject? servers;
        try
        {
            servers = Document()["mcpServers"] as JObject;
        }
        catch (JsonException)
        {
            servers = null;
        }

        _names = servers?.Properties().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray() ?? [];
        _servers.ItemsSource = _names;
        _servers.SelectedItem = selected;
        ReadSelected();
    }

    private void ReadSelected()
    {
        _error.IsVisible = false;
        var name = _servers.SelectedItem as string;
        JObject? server = null;
        if (name is not null)
        {
            try
            {
                server = Document()["mcpServers"]?[name] as JObject;
            }
            catch (JsonException)
            {
            }
        }

        _name.Text = name;
        _remove.IsEnabled = server is not null;
        var stdio = (string?)server?["transport"] != "http";
        _transport.SelectedIndex = stdio ? 0 : 1;
        _address.Text = (string?)server?[stdio ? "command" : "url"];
        _arguments.Text = (server?["args"] as JArray)?.ToString(Formatting.Indented);
        _variables.Text = (server?[stdio ? "env" : "headers"] as JObject)?.ToString(Formatting.Indented);
        UpdateTransport();
    }

    private void UpdateTransport()
    {
        var stdio = _transport.SelectedIndex == 0;
        _address.PlaceholderText = UiText.Get(stdio ? "McpCommand" : "McpUrl");
        AutomationProperties.SetName(_address, _address.PlaceholderText);
        _arguments.IsVisible = stdio;
        _variables.PlaceholderText = UiText.Get(stdio ? "McpEnvironment" : "McpHeaders");
        AutomationProperties.SetName(_variables, _variables.PlaceholderText);
    }

    private void Write(bool remove)
    {
        try
        {
            var previous = _servers.SelectedItem as string;
            var document = Document();
            var servers = document["mcpServers"] as JObject ?? throw new JsonException();
            var name = _name.Text?.Trim();
            if (remove && previous is not null)
            {
                servers.Remove(previous);
            }
            else if (!remove && !string.IsNullOrWhiteSpace(name) && (name == previous || !servers.ContainsKey(name)))
            {
                var stdio = _transport.SelectedIndex == 0;
                var address = _address.Text?.Trim();
                if (string.IsNullOrEmpty(address) || !stdio &&
                    (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http")))
                {
                    throw new ArgumentException();
                }

                var server = new JObject { ["transport"] = stdio ? "stdio" : "http", [stdio ? "command" : "url"] = address };
                if (stdio && !string.IsNullOrWhiteSpace(_arguments.Text))
                {
                    var arguments = JArray.Parse(_arguments.Text);
                    if (arguments.Any(argument => argument.Type != JTokenType.String))
                    {
                        throw new ArgumentException();
                    }

                    server["args"] = arguments;
                }

                if (!string.IsNullOrWhiteSpace(_variables.Text))
                {
                    server[stdio ? "env" : "headers"] = JObject.Parse(_variables.Text);
                }

                if (previous is not null && previous != name)
                {
                    servers.Remove(previous);
                }

                servers[name] = server;
            }
            else
            {
                throw new ArgumentException();
            }

            var edited = document.ToString(Formatting.Indented);
            _library.SaveServers(edited);
            _json.Text = edited;
            RefreshNames(remove ? null : name);
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error) when (error is ArgumentException or IOException or JsonException or UnauthorizedAccessException)
        {
            _error.Text = UiText.Get("McpLibraryInvalid");
            _error.IsVisible = true;
        }
    }
}
