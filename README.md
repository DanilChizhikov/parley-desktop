<p align="center">
  <img src="packaging/Parley.Desktop.png" width="96" alt="">
</p>

<h1 align="center">Parley Desktop</h1>

<p align="center">
  Run coding agents across multiple projects in one workspace on Windows, macOS and Linux.<br>
  Use your existing Claude Code or Codex sign-in, or connect an OpenAI-compatible model.
</p>

<p align="center">
  <strong><a href="https://github.com/DanilChizhikov/parley-desktop/releases">Download Parley Desktop</a></strong>
  · <a href="#installation">Installation</a>
  · <a href="#start-a-chat">Quick start</a>
  · <a href="CHANGELOGS.md">Changelog</a>
  · <a href="LICENSE">Apache 2.0</a>
</p>

![A worktree chat with an inline code diff and a task checklist in Parley Desktop](docs/parley-showcase.png)

## Features

- **One workspace for your projects.** Switch between folders and chats while agents work in the background. Filter the sidebar to see which chats need input.
- **Parallel worktrees.** Give each task a branch and working directory. Review the diff and merge changes when ready.
- **Flexible chat panes.** Split the workspace to compare answers, follow a second task or switch providers mid-conversation.
- **Files and code navigation.** Browse and edit source files, inspect syntax-highlighted diffs, and find C# symbol usages across the active worktree.
- **Rich chat.** Write Markdown, attach files and images, inspect tool results, and open images returned by agents in a gallery.
- **Agent orchestration.** Follow delegated work in the agent graph, start role-based chats, or enable Lead Agent to coordinate parallel tasks, dependencies and independent reviews.
- **Personal Dot.** Reach your personal Dot through Dotmail in a separate workspace with independent conversations, optional project context and reported task updates.
- **Tools and permissions.** Choose when to approve actions, connect MCP servers, share skills and reuse presets across projects. Inspect an explicitly authorized running Unity editor from Plan mode.

The screenshots use the built-in preview with sample project data. See the [changelog](CHANGELOGS.md) for features included in each release. To regenerate the screenshots, run `./scripts/capture-readme.sh` (see [script options](scripts/README.md)).

### Follow delegated work

Open the agent graph to see how tasks are connected. Select a child agent to inspect its activity or open its chat. Use the menu next to **New chat** to start an orchestrator, worker or reviewer chat. Configure custom Markdown role presets under **Preferences → MCP and skills → Role presets**.

![The agent graph showing two completed subtasks in the light theme](docs/parley-agents.png)

### Lead Agent

Choose **Lead Agent** in the composer, select an available supervisor profile, and configure the worker provider, model and reasoning effort. The dedicated workspace tab shows the plan, dependencies, worker sessions, independent reviews, context usage when reported, blocked decisions and a copyable task ledger. Chat remains available while compatible tasks run in parallel. Tasks with overlapping write scopes are scheduled separately. Scope declarations coordinate scheduling; they are not a filesystem sandbox. Normal tool permissions still apply.

The lead uses the normal parent chat with Claude Code, Codex or a configured OpenAI-compatible profile. It delegates by default but can act directly when explicitly asked, using the parent chat’s normal permissions and tools. Direct requests use one parent turn; parent turns wait for active workers in the same scope, while blocked tasks do not prevent new requests. Workers support Claude Code and Codex. OpenAI-compatible models can directly use only the tools exposed by their configured session. Lead runs share the parent project's working directory or verified worktree; unrelated worktrees remain independent. Stop pauses new dispatch without killing active workers; interrupted work is marked for explicit retry after restart.

![Lead Agent task ledger showing an accepted layout task, a blocked decision and a dependent queued task](docs/parley-lead.png)

### Personal Dot

Open **Personal Dot** from the left workspace rail, then select **New conversation**. These conversations have their own local history and do not require a coding project. They use the same personal Dot in ChatGPT, not a coding model provider or a new assistant identity. Dot retains its own memory, permissions and connected services.

#### Connect your mailbox

1. Set up your personal Dotmail address in ChatGPT and confirm which email address is authorized to contact it.
2. In Parley, open **Personal Dot → Connection settings**. Enter the authorized sender email, your personal Dotmail recipient address, and a provider-issued **App password**. Parley automatically uses the sender address as the mailbox login.
3. Leave **Mail provider** on Auto to detect exact supported email domains, choose your provider explicitly, or choose Other / custom. The built-in presets use the providers' secure defaults: [Gmail](https://developers.google.com/workspace/gmail/imap/imap-smtp), [Yahoo](https://help.yahoo.com/kb/imap-settings-sln4075.html), [Mail.ru](https://help.mail.ru/mail/login/mailer/), [Fastmail](https://www.fastmail.help/hc/en-us/articles/1500000277762-Setting-up-Samsung-Email), [iCloud](https://support.apple.com/en-la/102525), and [Yandex](https://www.yandex.com/support/yandex-360/customers/mail/en/mail-clients/others). Follow the provider-specific app-password instructions (for Gmail, [2-Step Verification and an eligible Google account](https://support.google.com/accounts/answer/185833) are required). These presets are endpoint defaults, not a guarantee that a particular account permits password-based mail access. For other domains or explicit custom configuration, expand **Advanced · custom mail servers** and enter provider endpoints. SMTP accepts 465 (implicit TLS) or 587 (required STARTTLS); IMAP accepts 993 (implicit TLS) or 143 (required STARTTLS). Saved manual settings remain until explicitly changed. Changing mailbox or server settings clears an unsaved app password. Accounts requiring OAuth-only authentication or a mailbox login different from the sender address are not supported.
4. Select **Save & test connection** to save the displayed draft and then authenticate the exact saved configuration over SMTP and IMAP TLS without sending mail. Use **Test connection** to recheck unchanged saved settings. Credentials are stored in the operating system credential store. Select **Disconnect** to disable the relay without removing conversation history. TLS certificate, hostname and revocation validation remain enabled; the connection test reports the failed SMTP/IMAP stage using only safe localized messages. For Gmail on macOS, if the system cannot establish certificate revocation status, the relay may independently verify current, signed Google CA CRLs against the exact trusted certificate chain. If VPN DNS returns no public IPv4 address for `c.pki.goog` or `crl.pki.goog`, only those two public certificate-authority names may be resolved through a bounded direct DNS request to `8.8.8.8`; no account or message data is sent to the resolver. Non-public addresses are never used for CRL retrieval, and DNS itself does not establish certificate trust. If revocation status remains unavailable, use a network that permits the certificate authority’s OCSP/CRL requests; do not change an otherwise valid app password or disable certificate checks merely to make the test pass.

The test verifies mailbox access, not delivery to Dot or the authenticity of individual replies. Parley exchanges email through the configured provider; it does not connect to a private Dot API or provide end-to-end encryption.

#### Send a message and review updates

- **Message only** is the default. Open the context selector to share a reviewed project name and instructions, or that brief plus explicitly selected regular files inside the project. File selection allows up to eight files, 1 MiB per file and 4 MiB combined. Review the file list and instructions before sending; Parley does not automatically scan or attach a project. Messages and selected material are sent through your mailbox and retained in the local conversation history. If your mailbox configuration changes while a draft is open, select **Review destination** before sending it separately.
- SMTP acceptance does not prove that Dot received or started the request. Replies are polled asynchronously and must match the expected Dotmail From address and the original email thread; unmatched mail is kept separate. Generic IMAP does not supply trustworthy sender authentication to Parley. Inspect a matching unverified reply and select **Accept this reply** to add that individual message. Acceptance does not verify the sender or grant trust to future mail.
- If delivery is uncertain, use **Check status** and check the original request before sending again. **Set aside uncertain delivery** explicitly allows a separate new request; it neither cancels nor retries the original, which may still receive a reply. Parley never automatically resends uncertain mail.
- Plain-text replies are supported. **Tasks** and **Graph** show the latest accepted structured report, when Dot supplies one, rather than inferred or live subagent activity. Inspect reported task details and dependencies, filter tasks, and pan, zoom, move nodes or fit the graph. Reported updates do not expose live tool events, token counts, context usage, model selection or guaranteed remote cancellation.

## Installation

Choose the build for your processor from [GitHub Releases](https://github.com/DanilChizhikov/parley-desktop/releases). The installers include the .NET runtime. Claude Code and Codex require their respective CLIs; install and sign in to the provider you plan to use. An OpenAI-compatible API does not require a provider CLI.

| Platform | x64 | ARM64 |
| --- | --- | --- |
| Windows | `win-x64-Setup.exe` | `win-arm64-Setup.exe` |
| macOS | `osx-x64.pkg` (Intel) | `osx-arm64.pkg` (Apple silicon) |
| Linux | `linux-x64.AppImage` or `amd64.deb` | `linux-arm64.AppImage` or `arm64.deb` |

Match the filename ending in the table. On Linux, mark the AppImage executable or install the Debian package with `sudo apt install ./<filename>.deb`. Stable releases also include a `PKGBUILD` for Arch Linux.

> [!IMPORTANT]
> Windows and macOS installers are unsigned. macOS packages are also unnotarized. SmartScreen or Gatekeeper may block installation.

See [Desktop releases](docs/releases.md) for update channels and package details.

## Start a chat

1. Select **Add folder** and choose a project folder.
2. In the composer, choose a provider and permission mode. Open the model picker to choose a model and reasoning effort. Parley remembers the last selection for each profile. Supported models also offer Claude Code **Ultracode** or Codex **Persistent**. **Preferences → Providers** opens profile settings in the same window. Claude Code and Codex can use an existing CLI sign-in. For an OpenAI-compatible API, add an endpoint and model. HTTPS endpoints accept a key stored in the system keychain. Loopback HTTP endpoints can run without a key.
3. Write a message with Markdown highlighting as you type. Press **Enter** or **Ctrl/Command+Enter** to send. **Shift+Enter** adds a line. In the chat view, **Shift+Tab** cycles permissions even when focus is outside the message editor.

## Working with chats

Chats stay active when you switch tabs or projects. A Claude chat keeps one Claude process while it is open. Background agents keep running between your messages and appear under **Details → Tasks**. When they finish, Claude continues in the chat on its own, and you can write while they run. Closing the tab or quitting Parley stops them after a confirmation. Worktree chats can run concurrently. Requests in the project's main working directory run one at a time. Use the composer to switch provider in a chat. Parley retains the transcript and workspace and passes recent completed dialog to the new provider on your next send. Expand a project in the sidebar to reopen a saved chat. **Reconnect** refreshes read-only history and attempts to acquire an available lease. **Take over this chat** explicitly takes ownership from the current writer.

Agent turns have no artificial total duration limit. Long-running tasks can finish without the previous fixed turn deadline. **Stop** and **Force stop**, provider liveness monitoring, and individual tool deadlines still apply.

Sending while a turn is running queues your message. Choose **Send** on a queued message to deliver it to the running Claude Code or Codex turn when supported. If delivery needs a new turn, **Stop and send** interrupts the current turn and sends that message next. Check the conversation before retrying a message marked **Unconfirmed**.

Choose **System**, **Light**, **Dark**, or **Dracula** in **Preferences → Appearance**.

The workspace rail switches between chats and the agent graph. Filter projects with **Needs attention**, use **Chat | Files** in the workspace header, and open the Details panel with **Ctrl/Command+I**. **Ctrl/Command+B** toggles the sidebar and **Ctrl/Command+,** opens Preferences.

Open **Details → Usage** to see the current chat's token counts and a breakdown by model, agent, or turn when available. The panel also shows context window usage and provider session and weekly limits, including reset times when reported.

**Chat auto-approve.** Enable the shield switch next to Preset for the selected chat, including before its first message. Confirm the scope; the switch starts off in new, duplicated and delegated chats. Disabling it stops new automatic decisions immediately, without changing provider permission modes or existing project rules. A request already waiting for your answer is not retroactively approved.

In Project preferences, **Chat auto-approve policy** defaults to existing project rules. The separate **Allow all ordinary tools** setting requires explicit confirmation and applies only to chats with the switch enabled. It can approve recognized ordinary commands, edits, patches and other supported tools; arbitrary commands and changes may be destructive, and their safety is not assessed. Plan review, user questions, permission grants, diagnostics, lead/handoff decisions and unrecognized or malformed requests remain outside this feature. Provider and platform enforcement still applies. The policy and each chat's switch persist independently.

Choose **Preset → Add preset…** to save the current chat's skills, MCP servers and auto-run skills for reuse. This action is available even before you create your first preset.

Open a second chat with **Split view**, **Ctrl/Command+\\**, or a chat tab's context menu. Each pane keeps its own draft, attachments and scroll position. Focus a pane to control its chat and show its Details. Closing a pane keeps the chat tab open.

Choose **New worktree chat** in the sidebar to select a base branch, name the new branch, choose a provider and role, and optionally send a first message. **Changes** shows the session's changed files and opens the merge review.

**Preferences → Updates** controls the Stable or Preview (beta releases) channel and automatic downloads. When a downloaded update is ready, open its release notes from the sidebar to restart and install it. Update preferences apply after restarting Parley. Unpackaged builds and Linux packages managed by the system package manager do not download in-app updates.

Open **Preferences → Updates → Preview chat UI** or run `./scripts/run.sh -s -- --preview`. The preview runs in a temporary workspace. Choose a scripted case from **Scenarios**, including approvals, questions, sign-in recovery, and cancellation.

### Images in chat

Use the composer’s attachment button to include PNG, JPEG, WebP or GIF images (up to 4 MB each, within the eight-attachment limit). Image input requires a compatible provider and model. Attached images appear in the chat, and images returned by supported agent tools (including image reads and screenshots) appear as a gallery grouped by turn. Click any image to inspect it individually. Choose **Fit** or **100%** in the viewer; when only a preview is available, Parley labels it accordingly.

![An attached reference image and two images returned by agent tools in a single turn gallery](docs/parley-images.png)

## MCP, skills and storage

**MCP and skills** shows the configuration resolved from `~/.parley/` and the project's `.parley/`. Put MCP definitions in `mcp.json` and each skill in a `skills/<folder>/SKILL.md` file. Project entries override global entries by name. MCP credentials use keychain references. Allow MCP connections when prompted for the chat. Servers stay connected while the chat's Claude process runs, so background agents can use them between turns. Start a new Codex chat to register a changed MCP tool set. Claude chats also list the Claude Code skills in the project's `.claude/skills` under **Project skills (Claude Code)**. They are on by default and can be turned off until the chat's first message, because Claude loads them when it starts. Run one with `/name args`. Parley passes the chosen skills as a plugin and does not load the project's other Claude settings.

Select **Import servers** in **Preferences → MCP and skills** or the MCP panel. Choose a detected configuration or open a JSON or TOML file. Parley reads stdio and HTTP definitions from Claude Code, Claude Desktop and Codex. For Claude Code, settings for the current project take precedence over user settings in the same file. Review any unavailable entries and choose a global or project destination. Existing names default to **Skip**. Use **Rename** to keep both entries or **Replace** to overwrite one.

Import stores environment values and HTTP headers in the system keychain. Environment references are resolved at import time. Keep credentials out of commands, arguments and URLs. Enable the servers you want to use after import.

Desktop stores workspace settings in the system's local application data directory and writes chat history to the project's `.parley/` directory. For a Git working tree, Desktop uses the repository's local excludes to keep `.parley/` out of Git status.

Linux keychain access requires `secret-tool` from libsecret and an unlocked Secret Service collection. Windows and macOS use Credential Manager and Keychain.

## Plan mode and Unity diagnostics

Plan mode lets agents inspect a project and ask questions before proposing changes. Codex uses native planning instructions and waits for answers to blocking questions; approving a plan continues in the selected permission mode. Ordinary configured MCP tools and arbitrary process or source-edit tools are not granted by Parley's Plan policy.

With the official Unity CLI and Pipeline package already installed, an ordinary chat for an open Unity project can optionally inspect its connected editor in Plan mode. The consent dialog identifies the exact project and editor; consent is scoped to the chat and is not saved as a reusable permission. Read editor status, memory and frame timing, or summarize a retained profiler frame. Entering and leaving Play Mode each require a separate explicit approval, even in other automatic permission modes. Project scripts and callbacks can have their own side effects.

The adapter does not expose arbitrary code or shell commands, launch a closed editor, alter source files or scenes, or run tests. See [Unity diagnostics](docs/unity-diagnostics.md) for prerequisites, tool names, identity checks and limits.

## Worktrees and files

New chats start in the main project folder by default. Select **Worktree** next to the permission mode before sending the first message to create a separate branch from HEAD. This requires Claude Code or Codex and a Git repository with a commit. If creation fails, the draft stays open and no message is sent. The working directory stays fixed for the rest of the chat. Delegated chats, duplicates and context handoffs to a new chat use the main project folder. The chat displays its active folder. Remove an inactive, clean worktree from the chat header. Its branch and chat history are kept. **Bypass permissions** is available in verified worktrees after confirmation. It runs commands and edits without approval, and the CLI may access files outside the worktree.

The **Files** tab browses the active chat's working directory, or the project folder before a chat is selected. Expand folders to load their contents and select a file to see a syntax-highlighted preview. Use **Open externally** for files outside the built-in preview, including binaries and files over 2 MiB.

Edit text in **Files** and save with **Save** or **Ctrl/Command+S**. If the file changes on disk, choose whether to reload it or overwrite the changed version. Parley prompts about unsaved edits before leaving the file. Right-click a project to remove it from the workspace while keeping its folder and chat history.

### Find C# usages

Code Vision displays clickable usage counts above C# declarations, including classes, methods, fields, properties, parameters and local variables. Open **Find Usages** by clicking a count, choosing it in the context menu, or pressing **Option+F7** on macOS / **Alt+F7** on Windows and Linux. **Command+Click** on macOS / **Ctrl+Click** on Windows and Linux jumps directly when there is one usage or opens the results panel when there are several.

Results are grouped by file with line and column positions. Select **Current worktree** or **Current file**, move between matches, and return to the starting location. The results stay open when navigating to another file. The background Roslyn index analyzes C# source without building or executing the project; it accounts for project and Unity assembly boundaries and excludes unresolved references.

![C# Code Vision counts above declarations and two usage results in another file](docs/parley-usages.png)

On macOS, press **Option+Backspace** to delete the previous word in the message editor or in an editable file.

## Build and run

Install the .NET 10 SDK and use Bash (Git Bash on Windows). The repository includes `lib/Parley.Core.dll`. `build.sh`, CI and release packaging use this assembly by default. In the Parley workspace, `run.sh` builds with the sibling `parley-core` project when `ParleyCoreProject` is unset. Set `ParleyCoreProject` to the absolute path of another Core project to use it, or set it to an empty value to use the bundled assembly.

The bundled DLL comes from `lib/netstandard2.1/Parley.Core.dll` in [Parley.Core.0.8.1.nupkg](https://github.com/DanilChizhikov/parley-core/releases/tag/0.8.1) at commit `dd2538ae6ff650d8d9aaac11f3b5535bd832019f000cf734b5aa776d6841d31b`. Its SHA-256 is `e37d74f50adc227fd14073adeeb3a3f1aedce25fa830e0ce68c13379832847f9`. When updating Core, use the same release assembly in both clients and refresh their checksums.

```sh
./scripts/build.sh
./scripts/run.sh -s
```

Run the verification batch with:

```sh
./scripts/build.sh
dotnet test Parley.slnx --configuration Release --no-build
node --test tests/workflow/*.test.cjs
```

See [script options](scripts/README.md) for debug builds and self-contained publishing.

Set `PARLEY_TEST_KEYCHAIN=1` when running the native credential round-trip test with an unlocked keychain.
