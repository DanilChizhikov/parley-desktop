# Parley Desktop context

Parley Desktop is a C#/.NET and Avalonia application for working with agents across multiple projects. Parley Core runs in the same process and enforces permission policy. Desktop is responsible for the interface, input, platform integrations, installers and updates.

The boundaries and requirements apply to the changed functionality; each PR is not expected to implement every item listed here:

- Check access to the Avalonia UI thread, cancellation of operations when a window closes, and disposal of subscriptions when switching projects.
- File, process, secret and host access is provided through injected abstractions. Secrets are stored in the OS keychain through `ISecretStore`; configuration contains references rather than secret values.
- Sessions are stored in `.parley/sessions/<guid>/`: `meta.json` contains the version, cwd and capability snapshot, and `messages.jsonl` is append-only. History is read incrementally; an interrupted final record must not destroy earlier records.
- A lease ensures one active writer. A second owner reads history; an explicit takeover revokes the previous owner's write authority. Resuming sessions across different hosts is deferred.
- Permission policy is enforced in Core. Full-auto requires worktree capability. Check that paths remain within the permitted directory, including through links.
- Timeouts, heartbeat/stalled states, rate limits and cooperative cancellation must be reported to the host. Retries are allowed for idempotent reads and model requests, but not for commands or file writes.
- MCP and skills are merged by name: project configuration overrides global configuration. MCP processes run with the project or worktree as their cwd.
- Desktop releases include Windows, macOS and Linux installers and update indexes on GitHub Releases. Check the platform, architecture and channel when selecting a package.

Apply ASP.NET Core, EF Core, SQLite and PostgreSQL recommendations only where their use is confirmed by the PR's code and configuration.

Check compatibility of public contracts and target platforms against the actual project files, configuration and calling code. Do not invent specific .NET versions, data schemas or guarantees that are absent from the supplied code.
