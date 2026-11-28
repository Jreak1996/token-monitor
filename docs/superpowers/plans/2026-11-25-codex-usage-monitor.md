# Codex Usage Monitor Implementation Plan

1. Establish a .NET Windows Desktop build. Use a console-based verification project with synthetic data for quota and token regressions.
2. Add an App Server stdio reader. Verify handshake, missing credits, optional windows, and sanitized failure states. Probe real field availability through the existing login when supported.
3. Add a read-only local rollout reader. Verify midnight boundaries, duplicate snapshots, archived files, partial reads, and cached input accounting.
4. Implement the approved WinForms panel, tray lifetime, refresh timing, notification deduplication, and current-user startup setting. Smoke-test the normal desktop entry point.
5. Publish a self-contained Windows x64 portable package. Run validation on the published entry point and document any fields unavailable for the current account.
