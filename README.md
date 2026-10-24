# Rconix Agent

The CounterStrikeSharp agent connects a CS2 server to Rconix.

## Native console streaming

The agent registers a native Source 2 `ILoggingListener` through tier0's logging API. It receives formatted engine messages, including native server command output, without launch-option changes, console files, detours, or replacing `Console.Out`.

Set `SendConsoleLogs` to `false` to disable capture. Otherwise `SEND_CONSOLE_LOGS` requests refresh a monotonic streaming deadline. Expiry, disconnection, and plugin unload stop forwarding. A bounded queue keeps WebSocket work off the engine logging thread; stale queued records are discarded when a streaming session ends. The gateway handles batching.

Records contain a big-endian unsigned four-byte epoch timestamp in seconds followed by UTF-8 text. Whitespace and newlines are preserved. Exceptionally long messages are split into bounded records without splitting surrogate pairs. Messages marked `LCF_DO_NOT_ECHO` are excluded, matching the engine's output visibility flag.

The native listener is unregistered on unload before its callback memory is released. It follows the Source 2 SDK's [logging API](https://github.com/alliedmodders/s2sdk/blob/cs2/public/tier0/logging.h) and [listener interface](https://github.com/alliedmodders/s2sdk/blob/cs2/public/tier0/loggingtypes.h). If tier0 or its listener exports are unavailable, the agent reports a warning and its other features continue working.

To smoke-test on a server, reload the agent, open its console page in Rconix, and execute `status`. The engine response should appear while the console streaming lease is active.

Managed plugins writing directly to process stdout bypass the engine logging API; this capture specifically targets engine console output.
