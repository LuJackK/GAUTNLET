# Test server and tester builds

How to run GAUNTLET's dedicated server on a rented Linux machine, and how testers get a desktop client that always matches it.

| File | Runs on | What |
|---|---|---|
| `setup.sh` | the server, once, as root | User, folders, firewall, SSH keys only, automatic updates, the systemd unit |
| `gauntlet@.service` | the server | systemd template: one server per UDP port (`gauntlet@7770`, `gauntlet@7771`, ...) |
| `example.env` | the server | Settings of one instance: `/etc/gauntlet/<port>.env` |
| `example-lobby.env` | the server | The same for a server in lobby mode (`-lobby`) |
| `deploy.sh` | your machine | Builds the Linux server, uploads it, restarts the instances, checks they came up |
| `publish-client.sh` | your machine | Builds the Windows client and pushes it to itch.io with butler |
| `release.sh` | your machine | `deploy.sh`, then `publish-client.sh`, from the same commit |
| `common.sh` | your machine | Shared by the three above |

The scripts on your machine are bash: on Windows run them from Git Bash, in the repository root, with the Unity editor closed (batch builds need the project to themselves). Placeholders below: `<your-vps-host>` is the server's IP address or DNS name, `<admin>` the login `setup.sh` creates for you, `<itch-user>/<itch-game>` your itch.io project. None of them are in the repository.

## How it fits together

- Every build carries a **build id**: the git short hash, with `-dirty` if it was built from uncommitted changes (`Assets/Editor/BuildIdentityStamp.cs`). The main menu shows it in the bottom-right corner. The editor is `editor`.
- On connecting, the client and server compare build id and network protocol (`NetProtocol.Version`). Different builds are refused with a message naming both ("The server runs build abc1234, you have def5678"). The editor may join a player host, but a dedicated server only lets it in with `-allowmismatch`.
- So the server and the testers' client must come from the same commit. `release.sh` does both from one commit and refuses to publish if the deploy fails or the ids differ; `publish-client.sh` refuses `-dirty` builds.
- Testers press **Join test server** on the main menu. The address is set once, on the `TestServerConfig` component of `Assets/Resources/NetworkManager.prefab` (`host:port`, a host name or an IP). `-testserver host:port` overrides it for one run, and `-jointestserver` presses the button at start. The password field next to the button is remembered and sent with every join.

## 1. Rent a server

Any small VPS with **Ubuntu 22.04 or 24.04** works (Hetzner, OVH, DigitalOcean, ...): 2 vCPU and 2 GB RAM is plenty for one or two servers of 8 players. Pick a region close to most testers.

When ordering, add **your SSH public key** (the provider puts it in root's `authorized_keys`). If you have none yet: `ssh-keygen -t ed25519` on your machine, then paste the contents of `~/.ssh/id_ed25519.pub`.

Optionally give it a DNS name (an A record such as `play.<your-domain>` pointing at its IP). Players can use the name or the IP.

Check you can log in: `ssh root@<your-vps-host>`.

## 2. Set it up (once)

From the repository on your machine:

```bash
scp -r Tools/Server root@<your-vps-host>:/root/gauntlet-setup
ssh root@<your-vps-host>
bash /root/gauntlet-setup/setup.sh --admin <admin>
```

`setup.sh` asks you to choose a sudo password for `<admin>`, then, before it turns off root login and password logins, asks you to check from a **second terminal** that your key works:

```bash
ssh -t <admin>@<your-vps-host> 'sudo -v && echo LOGIN-OK'
```

Type `YES` in the first terminal only once that printed `LOGIN-OK`. Anything else stops before SSH is touched, so you cannot lock yourself out; run it again when the login works.

Options: `--ports 7770-7779` (the UDP range the firewall opens; the first is enabled), `--ssh-port <n>`, `--pubkey <file>`. Running it again is safe.

Afterwards root cannot log in; use `ssh <admin>@<your-vps-host>`.

Settings of the first server: `/etc/gauntlet/7770.env` (map, player limit, name, password, extra arguments; see `example.env`). Edit it with `sudoedit /etc/gauntlet/7770.env`, then `sudo systemctl restart gauntlet@7770`. The password lives only in that file on the server, readable by root and the `gauntlet` group; the server reads it from the environment, so it never appears on a command line or in the log (the log says `password=set` or `none`).

A second server on the same machine:

```bash
sudo install -m 640 -o root -g gauntlet /etc/gauntlet/example.env /etc/gauntlet/7771.env
sudoedit /etc/gauntlet/7771.env
sudo systemctl enable --now gauntlet@7771
```

### A server in lobby mode

With `-lobby` the server starts in the lobby hub instead of a match. The first player to join owns the lobby (rules, map, Start match, Kick, Return to lobby); when they leave, the next player by join order takes over; when everyone leaves during a match, the server goes back to the hub by itself. Run one next to the match server, on the next port:

```bash
sudo install -m 640 -o root -g gauntlet /etc/gauntlet/example-lobby.env /etc/gauntlet/7771.env
sudoedit /etc/gauntlet/7771.env       # map, player limit, password; GAUNTLET_EXTRA_ARGS=-lobby
sudo systemctl enable --now gauntlet@7771
journalctl -u gauntlet@7771 -f        # wait for: [DedicatedServer] Ready. ... mode=lobby
```

Or turn the first server into a lobby server: set `GAUNTLET_EXTRA_ARGS=-lobby` in `/etc/gauntlet/7770.env` and `sudo systemctl restart gauntlet@7770`. Testers reach a server on another port with `-testserver <your-vps-host>:7771`, or by typing `<your-vps-host>:7771` into the address field of the Join screen.

## 3. Deploy

The Linux build needs **Linux Dedicated Server Build Support** for Unity 6000.3.2f1. In Unity Hub: Installs, the 6000.3.2f1 entry, Add modules, tick *Linux Build Support (Mono)* and *Linux Dedicated Server Build Support*. `deploy.sh` stops with this message if they are missing.

```bash
Tools/Server/deploy.sh <admin>@<your-vps-host>
```

It builds `Builds/Server-Linux` (`DedicatedServerBuild.BuildBatch -serverBuildTarget linux`), uploads it to `/opt/gauntlet/releases/<build id>`, points `/opt/gauntlet/current` at it, restarts every instance that has an env file, and then waits (120 s by default) for each instance to log `[DedicatedServer] Ready.` with the new build id. If one does not, it prints that instance's last journal lines and exits non-zero. Options: `--ports "7770 7771"`, `--skip-build`, `--timeout <s>`, `--ssh-port <n>`, `--keep <n>` (old releases kept, default 5).

The ready line says what is running, for example:

```
[DedicatedServer] Ready. name='GAUNTLET test server', build=abc1234, port=7770 (UDP), map=Map1, tickRate=..., maxPlayers=8, ..., password=set, diagnostics=off, lanDiscovery=off.
```

## 4. Logs

On the server:

```bash
journalctl -u gauntlet@7770 -f                 # follow
journalctl -u gauntlet@7770 --since today       # today's
journalctl -u gauntlet@7770 -b -o cat | grep -E '\[Auth\]|\[DedicatedServer\]|\[InputGuard\]'
systemctl status gauntlet@7770
```

What to look for: `[Auth] Refused client ...` (wrong build, password, full, too many attempts), `[Auth] ... did not complete the login check within 5 s; dropped.`, `[InputGuard] Kicked client ...`, `[DedicatedServer] Client N connected from <address>`, and in lobby mode `[Lobby] Lobby owner is now client N`, `[Lobby] Starting the match on ...`, `[Lobby] Returning everyone to the lobby hub.`, `[Lobby] Ignored ... only the lobby owner may do that`, `[Lobby] Kicking client ...`. The journal is capped at 1 GB and a month (`/etc/systemd/journald.conf.d/gauntlet.conf`).

If the server will not start, `journalctl -u gauntlet@7770 -n 100` shows why; `[DedicatedServer] Not started: ...` names the bad argument or map. The unit carries some systemd hardening (`ProtectSystem=strict` and others); if a future Unity version needs to write somewhere else, it shows up there as a permission error.

## 5. Tester builds on itch.io

Testers install the client through the **itch app**, which updates it by itself whenever you push.

### Once: the itch.io page

1. Log in at itch.io, Dashboard, **Create new project**.
2. Kind of project: *Downloadable*. Title and URL as you like; this gives the target `<itch-user>/<itch-game>` (your account name and the project's URL name).
3. Visibility & access: **Restricted** (only people with access can see and download it). Save.
4. You do not upload a file on the page; butler does that.

### Once: butler

1. Install butler: <https://itch.io/docs/butler/installing.html> (on Windows, download the zip, put `butler.exe` in a folder on your PATH). Check with `butler -V`.
2. Log in: `butler login`. It opens the browser and stores the key in your user profile. The scripts never ask for, store or print the key. For automation, set `BUTLER_API_KEY` in the environment instead.
3. Optionally, save the target so you need not type it: create `Tools/Server/publish.local.conf` (git ignores it) containing `ITCH_TARGET=<itch-user>/<itch-game>`.

### Every release

```bash
Tools/Server/release.sh <admin>@<your-vps-host> --target <itch-user>/<itch-game>
```

This refuses uncommitted changes, deploys the server and runs the deploy check, then builds the Windows client and pushes it (`butler push Builds/Client-Windows <itch-user>/<itch-game>:windows --userversion <build id>`) only if the deploy passed and the client's build id matches the server's.

Client only, for example when the server is unchanged:

```bash
Tools/Server/publish-client.sh --target <itch-user>/<itch-game>
```

It stops with a message if butler is missing or not logged in, and refuses a `-dirty` build unless given `--allow-dirty`. Remember that a client the server's build does not match is refused at login, so publish the client the server runs.

The first push creates the `windows` channel. On the page's Edit screen, under Uploads, check it is marked as a Windows executable (butler usually detects this).

### Giving testers access

A restricted page is only visible to people you grant access. The dependable way: on the project, **Distribute**, **Download keys**, generate one key per tester and send each their key's link; opening it while logged in adds the game to their itch library. (Check the exact menu names on itch.io when you do it; the dashboard changes from time to time.) Testers need an itch.io account and the itch app (<https://itch.io/app>).

What to send a tester:

1. The itch.io page link (or their download key link).
2. "Install the itch app, log in, open the game from your Library and press Install. It updates itself."
3. "Start the game and press **Join test server**." If the address is not built in (the `TestServerConfig` field is empty), tell them to add `-testserver <your-vps-host>:7770` to the launch options instead.
4. The password, if `/etc/gauntlet/7770.env` sets one. They type it in the field next to the button; it is remembered.

If a tester sees "The server runs build X, you have Y", their itch app has not updated yet (close and reopen it), or you deployed without publishing.

## The lobby-mode playtest (three or more remote players)

1. Deploy (`release.sh`, or `deploy.sh` plus `publish-client.sh`) and start a lobby-mode instance as above. Check `journalctl -u gauntlet@7771 -n 20` shows `mode=lobby` and the build you deployed.
2. Every tester updates through the itch app, starts the game and joins the lobby server (`-testserver <your-vps-host>:7771`, or the address in the Join screen), with the password if there is one.
3. Each tester checks they arrive in the hub with a character, can move and fight, and sees everyone in the Tab overlay. The first to join is marked (owner).
4. The owner changes a rule (teams 2, friendly fire, map) in the Tab overlay; the others see it change and cannot change it themselves (their buttons are greyed out). Everyone can switch team.
5. The owner presses **Start match**: everyone loads the map and respawns there. Then **Return to lobby** (Escape menu, or Tab): everyone is back in the hub.
6. The owner leaves (Escape, Main Menu). The next player by join order becomes owner (their Tab overlay now has the rules and Start match). The owner kicks someone: that player is back at the main menu with "You were removed from the lobby by ...".
7. Afterwards: `journalctl -u gauntlet@7771 --since -1h -o cat | grep -E '\[Lobby\]|\[Auth\]|Spawned client'` should show every join, the owner changes, the match start and the return, and no `Ignored ...` lines unless someone tried.

## Testing all of this on one machine

A Windows server build and the menu's button pointed at localhost:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.3.2f1/Editor/Unity.exe" -batchmode -quit -projectPath . -executeMethod DedicatedServerBuild.BuildBatch -serverBuildTarget windows -logFile -
Builds/Server-Windows/run-server.bat -port 7770 -password test
Builds/Server-Windows/GAUTNLET.exe -testserver localhost:7770
```

The client from the same commit has the same build id and gets in with the password typed next to **Join test server**; a client from another commit is refused with both ids named. Add `-lobby` to the server's arguments to try lobby mode, and start the client several times (or on several machines on the network, with `-testserver <this-machine's-address>:7770`) to have more than one player.
