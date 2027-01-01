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

- **One workspace for your projects.** Switch between projects and chats while agents work in the background, or group several local folders into one named project with shared chats. Filter the sidebar to see which chats need input.
- **Parallel worktrees.** Give each task a branch and working directory. Review the diff and merge changes when ready.
- **Flexible chat panes.** Split the workspace to compare answers, follow a second task or switch providers mid-conversation.
- **Files and code navigation.** Browse and edit source files, inspect syntax-highlighted diffs, and find C# symbol usages across the active worktree.
- **Rich chat.** Write Markdown, attach files and images, inspect tool results, and open images returned by agents in a gallery.
- **Interactive planning.** Review plans in the Details panel, resolve requirements with Guided Interview, or compare alternatives with Proposal Review before approving implementation.
- **Agent orchestration.** Follow delegated work in the agent graph, start role-based chats, or enable Lead Agent to coordinate parallel tasks, dependencies and independent reviews.
- **Personal Dot (experimental).** Reach your personal Dot through an explicitly configured HTTPS relay, with independent local conversations and reported task updates.
- **Tools and permissions.** Choose when to approve actions, connect MCP servers, share skills and reuse presets across projects. Inspect an explicitly authorized running Unity editor from Plan mode.

The screenshots use the built-in preview with sample project data. See the [changelog](CHANGELOGS.md) for features included in each release. To regenerate the screenshots, run `./scripts/capture-readme.sh` (see [script options](scripts/README.md)).

### Follow delegated work

Open the agent graph to see how tasks are connected. Drag the graph canvas to pan and drag the Details divider to resize the inspector. Select a child agent to inspect its activity or open its chat. Use the menu next to **New chat** to start an orchestrator, worker or reviewer chat. Configure custom Markdown role presets under **Preferences → MCP and skills → Role presets**.

![The agent graph showing two completed subtasks in the light theme](docs/parley-agents.png)

### Lead Agent

Choose **Lead Agent** in the composer, select an available supervisor profile, and configure the worker provider, model and reasoning effort. The dedicated workspace tab shows the plan, dependencies, worker sessions, independent reviews, context usage when reported, blocked decisions and a copyable task ledger. Chat remains available while compatible tasks run in parallel. Tasks with overlapping write scopes are scheduled separately. Scope declarations coordinate scheduling; they are not a filesystem sandbox. Normal tool permissions still apply.

The lead uses the normal parent chat with Claude Code, Codex or a configured OpenAI-compatible profile. It delegates by default but can act directly when explicitly asked, using the parent chat’s normal permissions and tools. Direct requests use one parent turn; parent turns wait for active workers in the same scope, while blocked tasks do not prevent new requests. Workers support Claude Code and Codex. OpenAI-compatible models can directly use only the tools exposed by their configured session. Lead runs share the parent project's working directory or verified worktree; unrelated worktrees remain independent. Stop pauses new dispatch without killing active workers; interrupted work is marked for explicit retry after restart.

![Lead Agent task ledger showing an accepted layout task, a blocked decision and a dependent queued task](docs/parley-lead.png)

### Personal Dot (experimental)

Open **Personal Dot** from the left workspace rail. The pinned conversation and additional conversations have their own local history and do not require a coding project. This preview does not synchronize the main ChatGPT conversation and does not provide a public interactive API to Personal Dot.

1. Configure or obtain access to a trusted private relay supporting the [Core v1 protocol](https://github.com/DanilChizhikov/parley-core/blob/0.9.0/docs/personal-dot.md). No relay endpoint or credential is bundled.
2. Open **Personal Dot → Connection settings**, select the relay connection method, enter its HTTPS base URL and access token, then save and test. Credentials are stored in the operating system credential store. A successful non-mutating test proves authenticated reachability, not an active Dot event subscription.
3. Send a typed message. Relay acceptance does not prove delivery or execution. A pending or uncertain attempt is retained across interruptions and is not automatically resent. Replies are read asynchronously; there is no guaranteed realtime response. Tasks and Graph display actual reported updates, not inferred execution.

This preview supports only typed messages, not project context or attachments. The pinned local conversation cannot be deleted or renamed, and ordinary completed or empty conversations can be removed locally after confirmation. Local deletion does not remove remote history or free relay capacity. Limits and profile isolation are documented in the [relay preview guide](docs/personal-dot-relay-local.md).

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

See [Desktop releases](docs/releases.md) for update channels and package details. On macOS 13 and later, the main workspace participates in Stage Manager as a primary window, including when returning to a fullscreen Split View after switching Spaces.

## Start a chat

1. Open the project-add menu and choose **Add folder…** for one local folder, or **New multi-folder project…** to group several folders into one project.
2. In the composer, choose a provider and permission mode. Open the model picker to choose a model and reasoning effort. Parley remembers the last selection for each profile. Supported models also offer Claude Code **Ultracode** or Codex **Persistent**. **Preferences → Providers** opens profile settings in the same window. Claude Code and Codex can use an existing CLI sign-in. For an OpenAI-compatible API, add an endpoint and model. HTTPS endpoints accept a key stored in the system keychain. Loopback HTTP endpoints can run without a key.
3. Write a message with Markdown highlighting as you type. Press **Enter** or **Ctrl/Command+Enter** to send. **Shift+Enter** adds a line. In the chat view, **Shift+Tab** cycles permissions even when focus is outside the message editor.

## Working with chats

Chats stay active when you switch tabs or projects. A Claude chat keeps one Claude process while it is open. Background agents keep running between your messages and appear under **Details → Tasks**. When they finish, Claude continues in the chat on its own, and you can write while they run. Closing the tab or quitting Parley stops them after a confirmation. Worktree chats can run concurrently. Requests in the project's main working directory run one at a time. Use the composer to switch provider in a chat. Parley retains the transcript and workspace and passes recent completed dialog to the new provider on your next send. Expand a project in the sidebar to reopen a saved chat. **Reconnect** refreshes read-only history and attempts to acquire an available lease. **Take over this chat** explicitly takes ownership from the current writer.

Agent turns have no artificial total duration limit. Long-running tasks can finish without the previous fixed turn deadline. **Stop** and **Force stop**, provider liveness monitoring, and individual tool deadlines still apply.

Sending while a turn is running queues your message. Choose **Send** on a queued message to deliver it to the running Claude Code or Codex turn when supported. If delivery needs a new turn, **Stop and send** interrupts the current turn and sends that message next. Check the conversation before retrying a message marked **Unconfirmed**.

Choose **System**, **Light**, **Dark**, **Dracula**, **Graphite**, **Sunset**, **Cherry**, or **Mint** in **Preferences → Appearance**. Workspace surfaces use graduated colors across these themes.

The workspace rail switches between chats and the agent graph. Filter projects with **Needs attention**, use **Chat | Files** in the workspace header, and open the Details panel with **Ctrl/Command+I**. **Ctrl/Command+B** toggles the sidebar and **Ctrl/Command+,** opens Preferences.

Open **Details → Usage** to see the current chat's token counts and a breakdown by model, agent, or turn when available. The panel also shows context window usage and provider session and weekly limits, including reset times when reported.

**Chat auto-approve.** Enable the shield switch next to Preset for the selected chat, including before its first message. Confirm the scope; the switch starts off in new, duplicated and delegated chats. Disabling it stops new automatic decisions immediately, without changing provider permission modes or existing project rules. A request already waiting for your answer is not retroactively approved.

The switch's confirmation directly grants recognized ordinary reads, edits, patches, terminal commands and tool calls to separately authorized, attached MCP servers for this chat; there is no additional global enablement. Arbitrary commands and changes may be destructive, and their safety is not assessed. Existing project rules still apply independently even when the switch is off. All chats enabled under the older permission contract display **Update consent** and remain off until the user explicitly confirms the current ordinary-tool and attached-MCP scope. Older saved project rules still apply independently. MCP calls may have external or destructive effects; the switch does not attach, enable or authorize new servers, and stale or unknown MCP registrations and invalid permission protocol requests are not auto-approved. Plan review, user questions, permission grants, diagnostics and delegation decisions remain manual. Auto-approve answers ordinary permission cards using the same one-time Allow decision as the button, only for the exact owning chat; provider and platform enforcement still applies. An opted-in lead or worker chat never grants consent to other chats.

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

Desktop stores workspace settings in the system's local application data directory and writes single-folder chat history to the project's `.parley/` directory. Multi-folder projects use an application-managed project directory for their shared chat history. For a Git working tree, Desktop uses the repository's local excludes to keep `.parley/` out of Git status.

Linux keychain access requires `secret-tool` from libsecret and an unlocked Secret Service collection. Windows and macOS use Credential Manager and Keychain.

## Planning and Unity diagnostics

Open the composer's permission menu and choose a style under **Planning**:

- **Plan**: inspect the project and propose implementation steps before making changes.
- **Guided Interview**: ask the agent to investigate existing files first, then clarify requirements in short rounds. The final plan can include a draft `GLOSSARY.md` and architectural decision records under `docs/adr/`; document edits are implementation steps, not part of the interview.
- **Proposal Review**: compare recommendations and alternatives in **Details → Plan**. Choose A, B or C for each decision, or type a numbered choice such as `2b`. Expand **Why this approach?** for the rationale. **Send feedback** requests another round; **Accept all** uses the recommended option for remaining open decisions, and **View plan** requests the final plan when all decisions are made. Neither action approves implementation. If the provider exceeds the review limit, discard and restart with a smaller scope.

When a plan is ready, its review opens in **Details → Plan** with a copy action, **Keep planning** for feedback, and the available explicit approval options. A pending review is indicated even if the panel is closed. The final plan always requires separate approval, including when chat auto-approve is enabled. Codex uses native planning instructions and waits for answers to blocking questions; approving a plan continues in the selected permission mode. Ordinary configured MCP tools and arbitrary process or source-edit tools are not granted by Parley's Plan policy.

With the official Unity CLI and Pipeline package already installed, an ordinary chat for an open Unity project can optionally inspect its connected editor in Plan mode. The consent dialog identifies the exact project and editor; consent is scoped to the chat and is not saved as a reusable permission. Read editor status, memory and frame timing, or summarize a retained profiler frame. Entering and leaving Play Mode each require a separate explicit approval, even in other automatic permission modes. Project scripts and callbacks can have their own side effects.

The adapter does not expose arbitrary code or shell commands, launch a closed editor, alter source files or scenes, or run tests. See [Unity diagnostics](docs/unity-diagnostics.md) for prerequisites, tool names, identity checks and limits.

## Projects, worktrees and files

### Multi-folder projects

Choose **New multi-folder project…** from the project-add menu, enter a name, add one or more local folders and select **Create project**. All chats in that project share its folder list; the Files view groups the roots by alias, and each folder's `AGENTS.md` and `CLAUDE.md` instructions apply within that folder. Use **Manage folders** from the project location or project settings to add, remove or reconnect roots. Stop active work before changing the membership. Removing a root does not delete files on disk.

Multi-folder chats do not support worktrees or Bypass permissions. With the bundled Core 0.9.0, Codex multi-folder chats do not offer Accept Edits; use Manual or Plan. Existing provider and tool permissions still apply. For a worktree, open its repository as a single-folder project instead.

### Worktrees

New chats in single-folder projects start in the main project folder by default. Select **Worktree** next to the permission mode before sending the first message to create a separate branch from HEAD. This requires Claude Code or Codex and a Git repository with a commit. If creation fails, the draft stays open and no message is sent. The working directory stays fixed for the rest of the chat. Delegated chats, duplicates and context handoffs to a new chat use the main project folder. The chat displays its active folder. Remove an inactive, clean worktree from the chat header. Its branch and chat history are kept. **Bypass permissions** is available in verified worktrees after confirmation. It runs commands and edits without approval, and the CLI may access files outside the worktree.

The **Files** tab browses the active chat's working directory, or the project folder before a chat is selected. Expand folders to load their contents and select a file to see a syntax-highlighted preview. Use **Open externally** for files outside the built-in preview, including binaries and files over 2 MiB.

Edit text in **Files** and save with **Save** or **Ctrl/Command+S**. If the file changes on disk, choose whether to reload it or overwrite the changed version. Parley prompts about unsaved edits before leaving the file. Right-click a project to remove it from the workspace while keeping its folder and chat history.

### Find C# usages

Code Vision displays clickable usage counts above C# declarations, including classes, methods, fields, properties, parameters and local variables. Open **Find Usages** by clicking a count, choosing it in the context menu, or pressing **Option+F7** on macOS / **Alt+F7** on Windows and Linux. **Command+Click** on macOS / **Ctrl+Click** on Windows and Linux jumps directly when there is one usage or opens the results panel when there are several.

Results are grouped by file with line and column positions. Select **Current worktree** or **Current file**, move between matches, and return to the starting location. The results stay open when navigating to another file. The background Roslyn index analyzes C# source without building or executing the project; it accounts for project and Unity assembly boundaries and excludes unresolved references.

![C# Code Vision counts above declarations and two usage results in another file](docs/parley-usages.png)

On macOS, press **Option+Backspace** to delete the previous word in the message editor or in an editable file.

## Build and run

Install the .NET 10 SDK and use Bash (Git Bash on Windows). The repository includes `lib/Parley.Core.dll`. `build.sh`, CI and release packaging use this assembly by default. In the Parley workspace, `run.sh` builds with the sibling `parley-core` project when `ParleyCoreProject` is unset. Set `ParleyCoreProject` to the absolute path of another Core project to use it, or set it to an empty value to use the bundled assembly.

**Bundled Core release:** `lib/Parley.Core.dll` is the netstandard2.1 assembly from the official [Parley Core 0.9.0 release](https://github.com/DanilChizhikov/parley-core/releases/tag/0.9.0), built from [source commit `8dd49c5`](https://github.com/DanilChizhikov/parley-core/commit/8dd49c5ef583a475226db61c8c258b5b7015992708e198a1f90c7e523204d32b). The DLL SHA-256 is `6251d1e8bf1abafd12af6d82fac6cc1e3ab90797321e416549bf06de14f89911`. The published `Parley.Core.0.9.0.nupkg` SHA-256 is `cbef366840dae803158ef8477199b8ccc09e31b51ca141592d565cedeb8a8a95`. Both clients should use this same release assembly. Defined experimental relay limits and consent requirements continue to apply.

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
