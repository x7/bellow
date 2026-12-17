# Bellow

A fast, native API client for Linux, Windows and macOS. Build HTTP, GraphQL and WebSocket requests, keep them in collections, and turn them into code. No account, no cloud sync, no Electron.

![Bellow](docs/screenshot.png)

Bellow is written in C# with [Avalonia](https://avaloniaui.net) and compiles to a single native binary with Native AOT. It starts instantly, uses a fraction of the memory of browser-based clients, and stores everything as plain JSON files you can commit next to your code.

## Features

**Requests**

- Any method, query params, headers, auth and body. Params stay in sync with the URL both ways, and anything can be switched off with its checkbox instead of deleted.
- Bodies: JSON (with formatting and inline errors), GraphQL (query plus variables), XML, plain text, URL-encoded forms and multipart with file uploads.
- Auth: bearer token, basic, or an API key in a header or the query string.
- Environments hold variables you use anywhere as `{{name}}`. Built-ins: `{{$guid}}`, `{{$timestamp}}`, `{{$isoTimestamp}}`, `{{$randomInt}}`, `{{$randomHex}}`. Undefined variables are flagged under the URL bar before you send.
- WebSocket tabs: connect, send messages and watch the conversation.

**Responses**

- Pretty-printed bodies with syntax colouring, search (Ctrl+F) and optional line wrap.
- Filter JSON with a path like `$.items[*].name`.
- Status, timing (hover for waiting vs download), size, response headers and the exact request that went out.
- Images render inline, binary bodies show as a hex dump, and any body can be saved to a file.

**Code and import**

- Paste a curl command into the URL bar and it becomes a request.
- The Code button turns any request into curl, Python (requests), JavaScript (fetch), Go, C# (HttpClient) or an `.http` file.
- Import and export Postman collections (v2.1) and environments.

**Organising**

- Collections and folders in the sidebar, with a filter. Drag requests and folders to move them.
- Run a whole collection or folder in order and see what passed and failed.
- History of everything you send.
- Open tabs, expanded folders and the layout come back after a restart, unsaved tabs included.
- Dark and light themes.

## Screenshots

| Code export | Collection runner |
| --- | --- |
| ![Code export](docs/code.png) | ![Collection runner](docs/runner.png) |

![Light theme](docs/light.png)

## Install

Download the [latest build](https://github.com/x7/bellow/releases/latest).

- **Windows:** unpack `bellow-windows.zip` and run `bellow.exe`.
- **macOS:** unpack `bellow-macos-arm64.zip` (Apple silicon) or `bellow-macos-x64.zip` (Intel) and move `Bellow.app` to Applications. The app isn't notarized, so macOS will ask you to allow it in Privacy & Security the first time.
- **Linux (x86-64):** unpack `bellow-linux.tar.gz` and run `bellow`, or `install.sh` to add it to your app menu.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet run --project src/Bellow
```

A release build compiles to a single native binary. On Linux that needs `clang` (or pass `-p:CppCompilerAndLinker=gcc` to use gcc) and the zlib development package.

```sh
dotnet publish src/Bellow -c Release -r linux-x64 -o publish
./publish/bellow
```

Use `-r win-x64` or `-r osx-arm64` for the other platforms.

## Shortcuts

| Key | Action |
| --- | --- |
| Ctrl+Enter | Send (or send the message on a connected WebSocket) |
| Ctrl+S | Save |
| Ctrl+N | New request |
| Ctrl+W | Close tab |
| Ctrl+L | Focus the URL bar |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous tab |
| Ctrl+F | Search the response or an editor |

Right-click anything in the sidebar to add, rename, duplicate, run, export or delete it. Right-click a tab to close others, close all or duplicate it. Middle-click closes a tab.

## Your data

The first launch adds an Examples collection and an `httpbin` environment to play with. Delete them whenever you like.

Everything lives in `~/.local/share/bellow` on Linux (`%LOCALAPPDATA%\bellow` on Windows, `~/Library/Application Support/bellow` on macOS):

```
collections/<collection>/<folder>/<request>.json
environments/<name>.json
history.json
settings.json
session.json
```

One file per request, in folders that match the sidebar, so collections diff cleanly and can live in git. Set `BELLOW_HOME` to use a different folder.

## Tests

```sh
dotnet test
```

The tests cover the curl parser and exporter, code generation, the JSON filter, variables, query strings, formatting, storage, moving requests, Postman import and export, and real requests against a local HTTP listener.

## License

MIT. Public Sans and JetBrains Mono are under the SIL Open Font License, in `src/Bellow/Assets/Fonts`.
