# Unity diagnostics

In Plan mode, Parley can connect to a running Unity Editor with the official Unity CLI and its Pipeline package already installed. Parley uses the CLI in the user's standard `.unity/bin` location; it does not install it, change its configuration, search arbitrary PATH executables or start a different editor.

Open an ordinary chat for the project's exact Unity root (not a worktree or delegated/Lead execution). On the first Plan submission where an unambiguous running editor is available, an existing consent dialog identifies the project, process and port. Allow diagnostics or continue without them. Consent is held in memory for this chat and exact editor identity, not saved as a reusable tool rule; reopening the chat requires consent again. A disappeared, restarted or changed target must be confirmed again. Normal configured MCP remains unavailable in Plan.

The fixed tools are:

- `unity_status`: play mode, readiness and retained profiler frame range.
- `unity_performance`: allocation/reservation/Mono bytes and current unscaled frame duration in Play Mode.
- `unity_profiler_summary`: read a retained frame and thread; reports the longest inclusive samples among the first at most 2,048 samples, with a maximum 50 displayed.
- `unity_play` / `unity_stop`: request entering or leaving Play Mode, each with an explicit approval even after a plan is approved or in an automatic permission mode. No persistent Always Allow rule applies.

All connections use the fixed executable, canonical root and exact editor PID, port and start time. The verified file is held open while the CLI starts; file identity and kernel change/modify timestamps are rechecked immediately before launch, independently of the content digest verified outside the session lease. The prepared synchronous process start holds the exact session ownership gate only until the child starts; output and waits occur outside it. Consent and both the original caller and linked execution cancellation tokens are rechecked at admission. A host-defined guarded expression performs the fixed diagnostic inside the selected editor and rejects changed identity. The interface never accepts arbitrary script expressions, command strings, paths or shell commands. It relies on the locally installed CLI and Unity Pipeline transport; it is not an OS sandbox or protection against another program running as the same local user. On Unix the executable still starts by path: the held file identity and kernel timestamps detect changes up to the final check, not a malicious replacement racing the OS launch itself. Parley does not edit project files, scenes or Git through these tools; **Play/Stop can run the project's own callbacks, which may have side effects**. A timed-out Play or Stop may have reached the editor; check status before issuing another approved request. A full profiler recording controller, launching a closed editor and running tests are not part of this initial adapter.

Unity diagnostics are included in Parley Desktop 0.10.0 with the published Parley Core 0.8.1 assembly. See the [README](../README.md#build-and-run) for the bundled assembly provenance and development build options.
