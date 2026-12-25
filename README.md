# Da Bude Smurt Servers

A small Windows app for a friend: see the game servers, and start, stop or restart them from any PC. It works through the panel's address and needs an access code and an AMP token. It looks like the Management Console. The program holds no key; it does hold the names, icons and join addresses of the servers, taken from `game-servers` when it is built, so build it again after adding a server.

- **Build:** `build.ps1` makes `Da Bude Smurt Servers.exe`. It takes its look from `game-servers` next to this folder.
- **Give access:** your friend needs an AMP account of their own, with a role that shows only what they may use. In the Management Console, open Settings, Manage friends, make an access code and send it to them privately. In the app they paste that code and an access token they made in AMP themselves.
- **Take it back:** take the code back on the same page, and disable their AMP account.
- **New version:** `build.ps1 -Release` raises the number in `version.txt` and tells the apps that are out there, so they show a notice. Send the new file yourself.
- **Music:** the song, pause and skip go through the Cloudflare Worker of `game-servers`, which checks the friend's keys at the panel.
- **Test:** `tests\remote-test.ps1`, with a made-up panel. Touches nothing real.
