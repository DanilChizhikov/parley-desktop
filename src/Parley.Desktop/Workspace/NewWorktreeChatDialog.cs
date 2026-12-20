using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;

using Parley.Desktop.Shell;

namespace Parley.Desktop.Workspace;

internal sealed class NewWorktreeChatDialog : DialogView<NewWorktreeChatRequest?>
{
    private readonly WorkspaceState _workspace;
    private readonly GitCommands _git;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ComboBox _projects = new();
    private readonly ComboBox _bases = new();
    private readonly ComboBox _providers = new();
    private readonly ComboBox _roles = new();
    private readonly TextBox _model = new();
    private readonly TextBox _branch = new();
    private readonly TextBox _prompt = new() { AcceptsReturn = true, MinHeight = 72, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _error = Typography.Text(null, "danger small");
    private readonly TextBlock _path = Typography.Text(null, "path");
    private readonly Button _create = new();
    private readonly RolePreset[] _presets;
    private IReadOnlyList<BackendProfile> _profiles = [];
    private string[] _branches = [];
    private int _generation;
    private bool _validating;

    internal NewWorktreeChatDialog(
        (WorkspaceState Workspace, string? Root, IEnumerable<RolePreset> Roles) context, GitCommands git)
    {
        _workspace = context.Workspace;
        _git = git;
        _presets = context.Roles.ToArray();
        Title = UiText.Get("NewWorktreeChat");
        Placement = DialogPlacement.Center;
        var cancel = new Button { Content = UiText.Get("CancelAction") };
        cancel.Classes.Add("quiet");
        cancel.Click += (_, _) => Close();
        _create.Content = UiText.Get("CreateAndStart");
        _create.Classes.Add("primary");
        _create.Click += async (_, _) => await SubmitAsync();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, _create }
        };
        _projects.ItemsSource = _workspace.Projects.Select(project => project.Name).ToArray();
        _roles.ItemsSource = new[] { UiText.Get("NoRole") }.Concat(_presets.Select(role => role.Name)).ToArray();
        _roles.SelectedIndex = 0;
        _branch.Classes.Add("path");
        _branch.Text = $"parley/chat-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
        _path.Text = Path.Combine(".parley", "worktrees", UiText.Get("NewWorktreeSessionFolder"));
        _error.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        _error.IsVisible = false;
        var project = Field("Projects", _projects);
        var basis = Field("BaseBranch", _bases);
        var provider = Field("ProviderAndModel", _providers);
        var role = Field("Role", _roles);
        var model = Field("ChooseModel", _model);
        var hint = UiText.Get("WorktreeDialogHint");
        var branch = Field("BranchName", _branch);
        var firstMessage = Field("FirstMessage", _prompt);
        var fields = new StackPanel
        {
            Spacing = 10,
            Children = { Pair(project, basis), branch, _path, Pair(provider, role), model, firstMessage, _error }
        };
        SetLayout(fields, actions, (IconGeometry.GitBranch, hint, "muted"));
        _projects.SelectionChanged += async (_, _) => await LoadProjectAsync();
        _providers.SelectionChanged += (_, _) =>
        {
            _model.Text = _providers.SelectedIndex >= 0 ? _profiles[_providers.SelectedIndex].Model : null;
            UpdateSubmit();
        };
        _bases.SelectionChanged += (_, _) => UpdateSubmit();
        _branch.TextChanged += (_, _) => UpdateSubmit();
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
        _projects.SelectedIndex = Math.Max(0, Array.FindIndex(_workspace.Projects.ToArray(), item => WorkspacePaths.Equal(item.Root, context.Root)));
    }

    private async Task LoadProjectAsync()
    {
        var index = _projects.SelectedIndex;
        if (index < 0)
        {
            return;
        }

        var generation = ++_generation;
        var project = _workspace.Projects[index];
        _profiles = _workspace.ProfilesFor(project).Where(profile => ChatPersistence.CanUseWorktree(profile.Kind))
            .Select(_workspace.LastChoice).ToArray();
        _providers.ItemsSource = _profiles.Select(profile => profile.DisplayName).ToArray();
        _providers.SelectedIndex = Math.Max(0, Array.FindIndex(_profiles.ToArray(), profile => profile.SameAccount(project.Profile)));
        _branches = [];
        _bases.ItemsSource = _branches;
        _error.IsVisible = false;
        UpdateSubmit();
        try
        {
            var token = _lifetime.Token;
            var branches = await _git.ReadAsync(project.Root, ["for-each-ref", "--format=%(refname:short)", "refs/heads"], token);
            var current = await _git.ReadAsync(project.Root, ["symbolic-ref", "--short", "HEAD"], token);
            if (generation != _generation || token.IsCancellationRequested)
            {
                return;
            }

            _branches = branches?.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries) ?? [];
            _bases.ItemsSource = _branches;
            _bases.SelectedIndex = Math.Max(0, Array.IndexOf(_branches, current?.Trim()));
            if (_branches.Length == 0)
            {
                ShowError("WorktreeRequiresRepository");
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (generation == _generation && !_lifetime.IsCancellationRequested)
            {
                ShowError("WorktreeRequiresRepository");
            }
        }
        finally
        {
            UpdateSubmit();
        }
    }

    private async Task SubmitAsync()
    {
        if (!_create.IsEnabled || _branch.Text?.Trim() is not { Length: > 0 } branch)
        {
            return;
        }

        var project = _workspace.Projects[_projects.SelectedIndex];
        var basis = _branches[_bases.SelectedIndex];
        var model = _model.Text?.Trim();
        var profile = _profiles[_providers.SelectedIndex] with { Model = string.IsNullOrEmpty(model) ? null : model };
        var role = _roles.SelectedIndex > 0 ? _presets[_roles.SelectedIndex - 1] : null;
        if (role != null)
        {
            var choice = role.ResolveProfile(profile, _profiles);
            if (choice.Profile == null)
            {
                _error.Text = UiText.Format(choice.Error!, role.PreferredProvider);
                _error.IsVisible = true;
                return;
            }
            profile = choice.Profile;
        }
        var prompt = _prompt.Text?.Trim() ?? string.Empty;
        var generation = _generation;
        _validating = true;
        IsEnabled = false;
        UpdateSubmit();
        try
        {
            var reference = "refs/heads/" + branch;
            var token = _lifetime.Token;
            var valid = !branch.StartsWith('-') && !_branches.Contains(branch, StringComparer.Ordinal) &&
                await _git.ReadAsync(project.Root, ["check-ref-format", reference], token) is not null;
            if (generation == _generation && !token.IsCancellationRequested)
            {
                if (valid)
                {
                    var start = new WorktreeStart(basis, branch);
                    Close(new NewWorktreeChatRequest(project, start, profile, role, prompt));
                }
                else
                {
                    ShowError("InvalidWorktreeBranch");
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (!_lifetime.IsCancellationRequested)
            {
                ShowError("WorktreeCreateFailed");
            }
        }
        finally
        {
            _validating = false;
            IsEnabled = true;
            UpdateSubmit();
        }
    }

    private void UpdateSubmit() => _create.IsEnabled = !_validating && !_lifetime.IsCancellationRequested &&
        _projects.SelectedIndex >= 0 && _bases.SelectedIndex >= 0 && _providers.SelectedIndex >= 0 &&
        !string.IsNullOrWhiteSpace(_branch.Text);

    private void ShowError(string resource)
    {
        _error.Text = UiText.Get(resource);
        _error.IsVisible = true;
    }

    private static StackPanel Field(string resource, Control control)
    {
        var label = UiText.Get(resource);
        AutomationProperties.SetName(control, label);
        var text = Typography.Text(label, "label");
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new StackPanel { Spacing = 4, Children = { text, control } };
    }

    private static Grid Pair(Control left, Control right)
    {
        Grid.SetColumn(right, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10, Children = { left, right } };
    }
}
