# Native proposal review discard recovery

Discarding an interactive native proposal review denies the pending request and retires that provider runtime. Automatic follow-up work and queued messages remain paused until an explicit new send. A new runtime is permitted only after the old backend has joined and its tools have been revoked.

Before releasing the native denial, Desktop reserves the runtime and creates an exclusive marker in the exact existing session runtime folder. Marker creation and takeover share the same runtime admission gate and the marker write is guarded by the current session lease. It removes only its own marker after verified cleanup under the session lease. If cleanup or marker removal fails, this chat stays quarantined; opening, taking over, deleting its history, or changing its runtime is refused. The marker contains only a random operation identifier, not chat content or provider credentials. Other chats remain available.

If the marker cannot be created, Desktop still retains its existing lease and a process-local quarantine. This fallback cannot promise protection after a forced process exit. Do not treat an idempotent disposal retry or application restart as proof that a provider process stopped. Recovery requires confirming the original runtime is stopped and its tools are no longer active; there is no automatic reset.
