<p align="center"><img src="docs/icon.svg" width="96" height="96" alt="The Shellhouse icon"></p>

<h1 align="center">Shellhouse</h1>

A terminal, SSH and remote desktop client for Windows and Linux.

> **This is a fork of [Elio](https://github.com/localtonet/elio)**, made from version 0.5.1. Nearly all of the code is the work of the Elio authors. Shellhouse is a separate project: it is not made, supported or endorsed by them. Please report problems with Shellhouse [here](https://github.com/LeanFoundry/shellhouse/issues), not to Elio.

## What is different from Elio

| | Elio | Shellhouse |
| --- | --- | --- |
| Tabs | Show when Claude Code works or waits | The same for Codex, Gemini CLI, Qwen Code, omp and any program that reports its status, and a tab takes the title its program sets |
| Sync | Elio's server, or one of your own | A folder on one of your SSH servers, your Google Drive ([in some builds](#google-drive)), or a sync server of your own. There is no default server |
| AI tools | A column beside the terminals and an MCP server | Removed |
| Localtonet | Sign-in, devices and access keys | Removed |
| Updates | From Elio's releases, signed with Elio's key | From [this repository's releases](https://github.com/LeanFoundry/shellhouse/releases), signed with [a key of our own](src/Elio.Core/update-keys.txt) |

**Both can be installed and run at the same time.** Shellhouse has its own program name, data folder, saved passwords and `shellhouse://` links. Only `ssh://` links are shared: they open in the one where you turned them on last.

**To move from Elio,** choose **Back up everything to a file** there and restore that file in Shellhouse. Devices from a Localtonet account are not in it.

## Get it

Download from the [releases page](https://github.com/LeanFoundry/shellhouse/releases/latest). .NET does not have to be installed.

- **Windows:** unpack the `.zip` and start `shellhouse.exe`. The program is not signed with a Windows certificate, so Windows may warn before it runs.
- **Linux:** install the `.deb` with `sudo apt install ./shellhouse-linux-x64.deb`, make the `.AppImage` executable and start it, or unpack the `.tar.gz`.

`SHA256SUMS` on the same page has the checksum of every file. There are no builds for macOS, Android or iOS. Their code is still here and can be [built](#build-it), but it has not been tried since the fork.

## What it does

- **Terminal.** Tabs, split panes and windows, drawn on the GPU by [libghostty-vt](https://ghostty.org). Session restore, search in the output, more than 200 themes, command suggestions, pictures (Kitty and Sixel), recording as asciicast.
- **Connections.** SSH with keys, agent, FIDO2, Kerberos, jump hosts, proxies and port forwards. Mosh, tmux (`tmux -CC`), Telnet, serial ports, local shells and WSL, Docker containers and Kubernetes pods.
- **Remote desktops.** RDP and VNC, directly or through SSH.
- **Files.** Two panes over SFTP and FTP, server to server copies, an editor and preview, folder comparison, archives, Zmodem, Xmodem and Ymodem.
- **Many servers.** Groups with shared defaults, a keychain, workspaces, broadcast input, snippets, one command on several servers, import from OpenSSH, PuTTY, Ansible and cloud providers.
- **Sharing.** Show a terminal to someone else, view only or with typing, encrypted from end to end. Outside your own network this needs [a server you run](docs/SYNC-SERVER.md).
- **[Plugins](docs/PLUGINS.md)** in any language, and an interface in 30 languages.

`Ctrl+Shift+P` lists every command, and `Ctrl+Shift+K` every shortcut. [Elio's README for version 0.5.1](https://github.com/localtonet/elio/blob/v0.5.1/README.md) describes each feature in detail. It holds for Shellhouse too, apart from the differences above.

### The icon on a tab

An amber arrow in a circle means that the program works. A green prompt means that it waits for you or has finished. The icon comes from what the program tells the terminal, so it works in WSL and over SSH as well:

- **By its title:** Claude Code, Codex, Gemini CLI, Qwen Code and omp. The title does not say whether the program has a question or is done.
- **By the Program Status Protocol** (`OSC 7501`): any program that sends it.

There is no icon when the program is set not to change the title, or in tmux unless tmux passes titles on. A name you give a tab yourself is never replaced.

### Sync

Open **Sync** and choose where the encrypted copy is kept. Use the same place and the same password on every device.

| Place | What it takes |
| --- | --- |
| **A folder on one of my servers** | An SSH server with SFTP that is saved in the list. A second device needs that server in its list first |
| **Google Drive** | A Google account. The copy is in a hidden folder that only this app can open; it cannot see your other files. Offered only in builds [made with a Google client id](#google-drive) |
| **My own sync server** | [A server you run](docs/SYNC-SERVER.md). More devices join with a one-time code or a QR code |

Your servers, groups, snippets, identities, workspaces and known host keys are synced, and saved passwords if you want. Everything is encrypted on your device with a key made from your password (Argon2id, AES-GCM). If you forget the password, only the recovery key opens the data. It is shown once.

### Where things are kept

`%LOCALAPPDATA%\Shellhouse` on Windows and `~/.local/share/Shellhouse` on Linux. If there is a folder named `data` beside the program, everything is kept there instead. The variable `SHELLHOUSE_DATA_DIR` names any other folder.

## Security

- Saved passwords and keys are in a vault encrypted with AES-GCM. The operating system keeps its key, or a password of your own or Windows Hello locks it.
- A server's key is remembered on the first connection. If it changes, Shellhouse stops before it sends anything.
- What plugins may do is described in [docs/PLUGINS.md](docs/PLUGINS.md). They never receive passwords or keys.
- An update is installed only when you press **Update and restart**, and only if its manifest is signed with a key built into the program and the file matches that manifest.

[SECURITY.md](SECURITY.md) says how to report a problem privately.

## Privacy

There is no telemetry and no account. Apart from the servers you connect to, Shellhouse uses the network only for:

- **The version check:** it asks GitHub for the latest release at each start and every six hours. **Check for new versions when Shellhouse starts** in Settings turns it off.
- **An update,** when you press the button: it is downloaded from GitHub.
- **Sync and shared terminals,** when you turn them on: to the place you chose, encrypted.
- **Importing servers from a cloud provider,** when you run it: to that provider.

## Build it

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download). The terminal engine for Windows and Linux (x64) is in the repository.

```bash
dotnet run --project src/Elio.Desktop
dotnet test tests/Elio.Tests
dotnet publish src/Elio.Desktop -c Release -r win-x64 -o publish     # one file; also linux-x64
```

The projects and folders are still called `Elio`, so that changes from Elio can be merged.

**The engine from source,** or for another system:

```bash
docker run --rm -v "$PWD:/src" -w /src ruby:3.3 sh build/native.sh win-x64 win-arm64 linux-x64 linux-arm64
```

On a Mac it is `sh build/native-apple.sh osx-arm64 osx-x64 ios`. The phone apps need `dotnet workload install android ios`. `sh build/macos-desktop-host.sh out`, also on a Mac, makes the helper behind **Open Mac screen**: put `out/shellhouse-desktop-host.zip` in `build/mac-host/` before you build for Windows. Without it that command is missing.

### Google Drive

Google lets only registered apps in. Create an OAuth client of the type **Desktop app** in the Google Cloud console, turn on the Google Drive API and allow the scope `drive.appdata`. Then build with `-p:GoogleClientId=... -p:GoogleClientSecret=...`, or set `SHELLHOUSE_GOOGLE_CLIENT_ID` and `SHELLHOUSE_GOOGLE_CLIENT_SECRET` before you start the program. The release workflow takes them from the repository secrets `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET`; without them the released programs do not offer Google Drive. While the Google project is in testing, a sign-in ends after seven days.

### Releases

A tag such as `v1.2.3` runs [the release workflow](.github/workflows/release.yml), which builds Windows and Linux (x64 and ARM64) and publishes them. A tag with a hyphen becomes a pre-release, which is not offered as an update.

For updates from inside the app, the workflow signs `update.json` with the private key in the secret `UPDATE_SIGNING_KEY`. A fork of this fork makes its own key with `sh build/update-key.sh <private key file>` and replaces the one in `src/Elio.Core/update-keys.txt`. Without the secret, a release is only announced.

## Repository layout

| Folder | Contents |
| --- | --- |
| `src/Elio.Terminal` | The engine binding, terminal sessions, what programs say about themselves |
| `src/Elio.Connections` | SSH, SFTP, FTP, transfers, local shells, Telnet, serial ports, VNC |
| `src/Elio.Rdp`, `src/Elio.MacHost` | Remote Desktop, and the helper that shows a Mac's screen |
| `src/Elio.Core` | The server library, vault, settings and translations |
| `src/Elio.Sync`, `server/Elio.SyncServer` | Sync, and the server for it |
| `src/Elio.UI` | The interface, shared by every system |
| `src/Elio.Desktop`, `src/Elio.Android`, `src/Elio.iOS` | The apps |
| `vendor/SSH.NET` | A changed copy of SSH.NET |
| `web`, `play-store` | Elio's website and store pictures, not used by Shellhouse |

[CONTRIBUTING.md](CONTRIBUTING.md) says how to send a change, and [CHANGELOG.md](CHANGELOG.md) what changed.

## License

[Apache License 2.0](LICENSE), like Elio. Copyright 2026 The Elio Authors and the Shellhouse Authors. [NOTICE](NOTICE) lists the work of others that is included. The JetBrains Mono fonts are under the [SIL Open Font License 1.1](src/Elio.UI/Fonts/OFL.txt).
