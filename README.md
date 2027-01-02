<p align="center"><img src="docs/banner.png" alt="DBSM: see, start and stop our game servers from your own PC" width="100%"></p>
<p align="center">A small Windows app for friends of Da Bude Smurt.</p>
<p align="center"><a href="https://github.com/TDSBG/DBSM/releases/latest"><img src="https://img.shields.io/github/v/release/TDSBG/DBSM?style=flat-square&label=latest&color=F06C08&labelColor=17181A" alt="Latest release"></a> <img src="https://img.shields.io/badge/for-Windows-F06C08?style=flat-square&labelColor=17181A" alt="for: Windows"> <img src="https://img.shields.io/badge/install-not_needed-F06C08?style=flat-square&labelColor=17181A" alt="install: not needed"> <img src="https://img.shields.io/badge/updates-by_itself-F06C08?style=flat-square&labelColor=17181A" alt="updates: by itself"></p>
<p align="center"><a href="https://github.com/TDSBG/DBSM/releases/latest"><b>Download</b></a> · <a href="#what-it-does">What it does</a> · <a href="#safety">Safety</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="https://dabudesmurt.me">Website</a> · <a href="https://discord.gg/jWZazVEz7Y">Discord</a></p>

<p align="center"><img src="docs/app.png" alt="The app with made-up servers" width="760"></p>

## Get the app

1. Download **DBSM.exe** from the [latest release](https://github.com/TDSBG/DBSM/releases/latest) and put it in a folder of your own, such as Documents. There is nothing to install.
2. Windows may warn you about an unknown publisher, because the app is not signed.
3. Open it, and paste the access code you were given and an access token from your own AMP account.

> [!NOTE]
> The app is of no use without a code. Codes are only given to friends.

## What it does

| | |
| --- | --- |
| 📊 **Status** | Players, memory, processor and lag of each server, and why a server stopped |
| ▶️ **Control** | Starts, stops and restarts servers. It can warn the players first |
| 💡 **The PC** | Shows if the server PC is on. With a second-level code: turns it on |
| 🎵 **Music bot** | What it plays, with pause and skip |
| 🖥️ **Panel** | Opens the AMP panel in your browser |
| ➕ **New servers** | With a second-level code: creates a server of a game you choose |
| 🌐 **Addresses** | With a second-level code: gives a server its own address |
| 🔄 **Updates** | Gets new versions by itself. See the [changelog](CHANGELOG.md) |

## Safety

- The program holds no keys and no addresses of the servers. Your keys are encrypted by Windows, on your PC only.
- An update is only installed if its checksum matches the one the owner announced in a different place than GitHub.
- Before your keys go to a new address, the app shows it and asks. Say no if you do not know the address.
- An access code works for a year. What you may do is decided by your AMP account. The owner can take a code back at any time.

<details>
<summary><b>For the owner: build, test, give access, publish</b></summary>

The look, the icons and the names of the servers come from the private `game-servers` project next to this folder, so the app cannot be built without it.

- **Build:** `build.ps1` makes `DBSM.exe`.
- **Test:** `tests\remote-test.ps1`, with a made-up panel and a made-up update. Needs Python. Touches nothing real.
- **Give access:** the friend needs an AMP account of their own, with a role that shows only what they may use. In the Management Console, open Settings, Manage friends, and make a code. Tick "Second level" if they may also create servers and delete their own, give them an address and turn on the server PC. Creating and deleting also need the right for that in their AMP role. For games that must be owned on Steam, make a Steam sign-in Public in AMP.
- **Full access for yourself:** on the same page, tick "Full access key" and paste a new token from your own AMP account. The app on your other PC then needs only this key. It works once, within an hour, and lets the app in for 24 hours.
- **Take it back:** remove the code on the same page, and disable their AMP account.
- **Publish a version:** raise `version.txt`, write what is new in `CHANGELOG.md`, commit and push. Then run `build.ps1 -Release`. It makes the release on GitHub and tells the apps that are out there.

</details>
