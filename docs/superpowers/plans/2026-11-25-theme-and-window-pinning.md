# System Theme and Window Pinning Implementation Plan

1. Verify that WinForms exposes a persistent tray theme option and applies the current app mode at startup and on Windows setting changes. Keep the dark palette available when auto-follow is disabled.
2. Add a resizable window class with DWM caption integration. Verify the pin sits immediately beside the native close control, toggles the topmost window style, and survives hiding the window.
3. Verify title bar hit testing, edge resizing, theme repainting, and the existing usage checks. Publish and inspect a new self-contained Windows x64 archive.
