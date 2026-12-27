# DBSM

A small Windows app for friends of Da Bude Smurt: see the game servers and start, stop or restart them from your own PC.

![The app with made-up servers](docs/app.png)

## Get the app

1. Download **DBSM.exe** from the [latest release](https://github.com/TDSBG/DBSM/releases/latest) and put it in a folder of your own, such as Documents. There is nothing to install.
2. Windows may warn you about an unknown publisher, because the app is not signed.
3. Open it, and paste the access code you were given and an access token from your own AMP account.

The app is of no use without a code. Codes are only given to friends.

## What it does

- Shows players, memory, processor and lag of each server, and why a server stopped.
- Starts, stops and restarts servers. It can warn the players first.
- Shows what the music bot plays, with pause and skip.
- Opens the AMP panel in your browser.
- With a second-level code: gives a server its own address.
- Updates itself. See the [changelog](CHANGELOG.md).

## Safety

- The program holds no keys and no addresses of the servers. Your keys are encrypted by Windows, on your PC only.
- An update is only installed if its checksum matches the one the owner announced in a different place than GitHub.
- Before your keys go to a new address, the app shows it and asks. Say no if you do not know the address.
- An access code works for a year. What you may do is decided by your AMP account. The owner can take a code back at any time.

## For the owner

The look, the icons and the names of the servers come from the private `game-servers` project next to this folder, so the app cannot be built without it.

- **Build:** `build.ps1` makes `DBSM.exe`.
- **Test:** `tests\remote-test.ps1`, with a made-up panel and a made-up update. Needs Python. Touches nothing real.
- **Give access:** the friend needs an AMP account of their own, with a role that shows only what they may use. In the Management Console, open Settings, Manage friends, and make a code. Tick "Second level" if they may also give servers an address.
- **Full access for yourself:** on the same page, tick "Full access key" and paste a new token from your own AMP account. The app on your other PC then needs only this key. It works once, within an hour, and lets the app in for 24 hours.
- **Take it back:** remove the code on the same page, and disable their AMP account.
- **Publish a version:** raise `version.txt`, write what is new in `CHANGELOG.md`, commit and push. Then run `build.ps1 -Release`. It makes the release on GitHub and tells the apps that are out there.
