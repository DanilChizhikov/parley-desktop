# Changelog

## [0.12.0] - 2027-01-01

### Added

- **Guided Interview** planning style: clarify requirements in short rounds and propose glossary and decision-record drafts for the explicitly approved implementation plan.
- **Proposal Review** planning style: compare recommendations and alternatives, retain open decisions across rounds, provide feedback and request a separate final plan. Accepting proposals does not approve implementation.
- **Multi-folder projects**: group local folders under one named project, share chats across those roots, browse files by alias and manage folder membership without deleting files. Shared chats do not support worktrees or Bypass permissions; Codex Accept Edits is unavailable for shared projects with the bundled Core 0.9.0.

### Changed

- Plan review opens in **Details → Plan** with a copy action, feedback and available explicit approval controls. Pending reviews remain discoverable when the panel is hidden, including in narrow or split views.
- Updated the provider and permission menus with explanatory descriptions and a dedicated Planning group.
- Refined workspace colors across all appearance themes and refreshed the README screenshots.

### Fixed

- Kept rounded card outlines continuous, centered provider icons and aligned the plan review footer across themes.
- Preserved pending plan reviews when switching chats, blocked queued implementation until explicit review and made discarded native proposal reviews retire their provider runtime before a new send can proceed. Uncertain cleanup retains a quarantine instead of assuming the old runtime stopped.
- Guarded multi-folder membership changes across windows and active or retired provider runtimes; isolated C# usage indexing across roots, respecting Unity assembly boundaries.
- Fixed the main workspace window's Stage Manager role on macOS 13 and later so it remains usable when returning to a fullscreen Split View after switching Spaces.

## [0.11.1] - 2026-12-30

### Fixed

- In Claude Code, Codex and OpenAI-compatible chats, the per-chat Auto-approve switch uses the same one-time Allow decision as ordinary permission cards, including standard tool invocations for reads, file edits, patches and terminal commands as well as calls to already-authorized, attached MCP servers. Provider and platform enforcement still applies.
- Standard eligible approvals no longer require a separate global auto-approve policy. The switch acts only in the exact owning chat and does not approve existing pending requests or create project-wide rules.

### Changed

- Chats enabled under the previous permission contract show **Update consent** and remain off until the user explicitly confirms the current scope. Existing project allow rules still apply independently; new, duplicated and delegated chats start with the switch off.
- The switch does not automatically approve plan review, user questions, explicit authority changes, permission grants, new server attachment, protected diagnostics or delegation decisions; separately configured handoff policies are unchanged. Invalid permission protocol requests and stale or unknown MCP registrations are not automatically approved. Enabling the switch does not assess the safety of commands or external effects.

## [0.11.0] - 2026-12-30

### Added

- Experimental **Personal Dot** workspace in the left rail, with a configured trusted private HTTPS relay, a pinned local conversation, independent conversations, and reported tasks and graph updates. Ordinary completed or empty conversations can be removed locally. This preview does not synchronize the main ChatGPT chat, expose a public Dot API, or send project context or attachments.
- Optional per-chat automatic approval of supported ordinary tools, including before the first message. Existing project rules remain the default; the wider policy requires explicit confirmation. New chats start with the switch off, and plan, question, grant, diagnostic and other mandatory approvals remain manual.
- Four additional appearance themes: Graphite, Sunset, Cherry and Mint.

### Changed

- Updated the bundled assembly to the official Parley Core 0.9.0 release.
- The Personal Dot workspace uses bounded asynchronous relay polling with a pending-response indicator, compact delivery states, and independently accessible Tasks and Graph views. Replies are not guaranteed realtime.
- Agent graph details have a resizable divider, centered empty states and a square-edged canvas.
- Release descriptions include a platform download table and checksums.

### Fixed

- Claude Code, Codex and OpenAI-compatible chats keep the displayed plan, task checklist and effective permission mode synchronized with provider updates and plan approval.
- MCP and Skills panels no longer show duplicated entries or empty states when refreshed or reopened.
- Improved shield contrast across themes, rounded the update button consistently, and preserved syntax-highlighting theme classification while chat views detach.

## [0.10.0] - 2026-12-28

### Added

- Dedicated **Lead Agent** mode with a selectable supervisor, configurable worker profiles, parallel tasks, dependency-aware scheduling, independent reviews, blocked decisions, context usage and a persistent task ledger. The lead can also handle explicitly requested direct work with the normal parent chat permissions.
- Optional diagnostics for an already-running Unity editor in Plan mode: editor status, memory and frame timing, retained profiler frame summaries, and individually approved Play/Stop controls. Access is scoped to the exact chat, project and editor; arbitrary code and shell commands are not exposed.

### Changed

- Updated the bundled assembly to Parley Core 0.8.1.
- Removed the artificial total duration limit for agent turns. Manual Stop/Force stop, provider liveness monitoring and individual tool deadlines still apply.
- Updated the README with Lead Agent and Unity diagnostics guidance and a new isolated preview screenshot.

### Fixed

- Codex native Plan mode retains planning instructions and waits for the blocking user-input tool before proposing a plan; approval continues with the selected permissions.
- Changing the Unity diagnostics catalog requires confirmation before stopping running background tasks. Runtime controls cannot be approved permanently or launched with a stale editor, revoked grant or lost session ownership.

## [0.9.0] - 2026-12-24

### Added

- Find C# symbol usages in Files with clickable Code Vision counts, Command/Ctrl-click navigation, and grouped worktree search results.
- Images attached to chat messages and returned by agent tools appear as clickable previews. Images from multiple tool calls in one turn share a gallery with individual Fit and 100% viewing.

### Changed

- The Usage panel shows a clearer token breakdown for the current chat, context window usage, and reset times for provider limits when available.
- **Shift+Tab** cycles permissions even when focus is outside the message editor. On macOS, **Option+Backspace** deletes the previous word in message and file editors.
- Updated the README with current features, installation guidance and application screenshots. Regenerate the screenshots with `./scripts/capture-readme.sh`.

### Fixed

- Chats preserve their scroll position when the layout changes, and the thinking indicator animates while a reply is pending.
- Aligned the composer placeholder, caret and Worktree checkbox, and adjusted the space available to the provider picker.
- **Add preset…** works both in an empty preset menu and when saved presets are already listed.
- File line numbers stay visible during horizontal scrolling, with more space between the gutter and the text.
- Adjusted the spacing around window controls and aligned the workspace tabs, auto-merge control, permission picker and usage ring.

## [0.8.0] - 2026-12-20

### Added

- Send queued messages and attachments into a running Claude Code or Codex turn when supported. Messages that need a new turn offer **Stop and send**. The queue shows failed or unconfirmed deliveries and lets you retry or remove them.
- The model picker shows the selected model's reasoning levels and offers Claude Code **Ultracode** or Codex **Persistent** when supported. Parley remembers the last model and reasoning settings for each provider profile.
- The composer highlights Markdown as you type, including code, links, headings and emphasis.

### Changed

- Updated the bundled assembly to Parley Core 0.8.0.
- Moved the restart action for downloaded updates to the sidebar, where it is available with the sidebar expanded or collapsed.

### Fixed

- Claude Code and Codex continue in the permission mode chosen when approving a plan. Codex uses answers and feedback to revise the plan before presenting it for approval again.
- Accepted prompts stay in history if a turn is stopped after reasoning starts. Closing a chat recovers queued text that is known to be undelivered.
- The project header and composer controls stay usable in narrow windows and split panes.

## [0.7.0] - 2026-12-18

### Fixed

- Claude no longer goes silent after it starts background agents. A Claude chat keeps one process across messages, so background agents keep running, their progress appears under **Details → Tasks**, and Claude continues in the chat when they finish.
- A message sent while a background task finishes no longer ends with an empty reply.
- Stopping a Claude reply keeps the chat's Claude process and its background work. **Force stop** still ends the process.
- MCP servers stay connected between messages of a chat.
- Claude replies no longer repeat a sentence when the CLI sends each content block as its own message.
- A subagent resumed with SendMessage no longer leaves its first card running in the agent graph.
- Code blocks no longer scroll past their last line, which left a large empty area below the code.

### Added

- Claude Code skills from the project's `.claude/skills` appear in the chat's **Skills** panel. All are on by default; turn any off before the first message. Run one with `/name args` exactly as in Claude Code. Parley passes only the chosen skills and still ignores the project's other Claude settings.
- Set `PARLEY_CLAUDE_TRACE=1` to write each Claude process's raw stream to `~/Library/Logs/Parley` (or the settings `logs` folder on Windows and Linux).

### Changed

- Settings have a scrollable navigation sidebar and redesigned pages for profiles, preferences, and project configuration.

## [0.6.1] - 2026-12-14

### Added

- Import MCP servers from Claude Code, Claude Desktop or Codex. Choose a project or the global library and resolve name conflicts before saving.

### Fixed

- Claude Code can use its native tools in Manual, Accept Edits and Plan modes while Parley still controls registered MCP tools.
- Answer questions and review plans in Plan mode. Move between questions without losing selections, add a custom answer or skip an individual question.
- Drag the right sidebar to resize it. Parley remembers the width across restarts. Double-click the divider to reset it.

## [0.6.0] - 2026-12-14

### Added

- Open multiple projects in one window and resume saved chats with Claude Code, Codex or an OpenAI-compatible endpoint.
- Run chats in parallel in separate Git worktrees. Review file changes and merge a branch from the chat.
- Split the workspace into panes, follow delegated tasks in the agent graph and switch providers without losing the conversation.
- Browse and edit project files with syntax highlighting and warnings when a file changes on disk.
- Configure project and global MCP servers and skills, choose an approval mode and store credentials in the system keychain.
- Install Parley Desktop on Windows, macOS and Linux for x64 and ARM64. Choose stable or preview updates in supported installations.
