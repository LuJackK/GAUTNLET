#!/usr/bin/env bash
# Prepares a fresh Ubuntu VPS (22.04 or 24.04) to run GAUNTLET dedicated servers.
#
# Run it ONCE, as root, on the server, from a copy of this folder:
#   scp -r Tools/Server root@<your-vps-host>:/root/gauntlet-setup
#   ssh root@<your-vps-host>
#   bash /root/gauntlet-setup/setup.sh --admin <your-admin-user>
#
# What it does:
#   1. Installs updates, ufw, unattended-upgrades and rsync.
#   2. Creates the unprivileged "gauntlet" user that runs the servers, and the folders:
#        /opt/gauntlet/releases/<build>   uploaded builds   (owned by the admin user)
#        /opt/gauntlet/current            symlink to the live build
#        /var/lib/gauntlet                the servers' working directory
#        /etc/gauntlet/<port>.env         one settings file per server (passwords live here only)
#   3. Creates the admin user you log in as, with the SSH keys root has now, sudo with a
#      password you choose, and password-free sudo for exactly the commands deploy.sh runs.
#   4. Installs the systemd unit gauntlet@.service and a journal size cap, and enables
#      gauntlet@<first port>.
#   5. Firewall: deny everything incoming except SSH and the game's UDP ports.
#   6. SSH: keys only, no root login. Only after you have confirmed, from a second terminal,
#      that you can log in as the admin user with your key and use sudo, so you cannot lock
#      yourself out.
#
# Options:
#   --admin <name>      admin login to create (required). Not "root", not "gauntlet".
#   --ports <a-b>       UDP port range to open (default 7770-7779). The first is enabled.
#   --ssh-port <n>      the SSH port to keep open (default: what sshd listens on, else 22).
#   --pubkey <file>     authorized_keys to give the admin (default: /root/.ssh/authorized_keys).
#   --yes               do not ask before hardening SSH (only if you have ALREADY tested the
#                       admin login; otherwise leave it out).
#
# It is safe to run again: every step checks what is already there.
set -euo pipefail

ADMIN=""
PORTS="7770-7779"
SSH_PORT=""
PUBKEY="/root/.ssh/authorized_keys"
ASSUME_YES=0
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

while [[ $# -gt 0 ]]; do
    case "$1" in
        --admin) ADMIN="${2:-}"; shift 2 ;;
        --ports) PORTS="${2:-}"; shift 2 ;;
        --ssh-port) SSH_PORT="${2:-}"; shift 2 ;;
        --pubkey) PUBKEY="${2:-}"; shift 2 ;;
        --yes) ASSUME_YES=1; shift ;;
        -h|--help) sed -n '2,36p' "$0"; exit 0 ;;
        *) echo "Unknown option: $1 (see --help)" >&2; exit 2 ;;
    esac
done

say() { printf '\n== %s\n' "$*"; }
die() { printf 'setup.sh: %s\n' "$*" >&2; exit 1; }

[[ $EUID -eq 0 ]] || die "run as root (ssh root@<host>, then bash setup.sh ...)."
[[ -n "$ADMIN" ]] || die "--admin <name> is required: the user you will log in as from now on."
[[ "$ADMIN" =~ ^[a-z_][a-z0-9_-]{0,31}$ ]] || die "--admin '$ADMIN' is not a valid user name."
[[ "$ADMIN" != "root" && "$ADMIN" != "gauntlet" ]] || die "--admin must not be root or gauntlet."
[[ "$PORTS" =~ ^([0-9]+)-([0-9]+)$ ]] || die "--ports must look like 7770-7779."
FIRST_PORT="${BASH_REMATCH[1]}"
LAST_PORT="${BASH_REMATCH[2]}"
(( FIRST_PORT >= 1024 && LAST_PORT <= 65535 && FIRST_PORT <= LAST_PORT )) || die "--ports out of range."
[[ -f "$HERE/gauntlet@.service" ]] || die "gauntlet@.service is not next to setup.sh; copy the whole Tools/Server folder."
[[ -s "$PUBKEY" ]] || die "$PUBKEY is empty or missing. Put your public key there first (your provider usually does), or pass --pubkey <file>."
grep -qE '^(ssh-|ecdsa-|sk-)' "$PUBKEY" || die "$PUBKEY does not look like an authorized_keys file."

if [[ -z "$SSH_PORT" ]]; then
    SSH_PORT="$(sshd -T 2>/dev/null | awk '/^port /{print $2; exit}')"
    SSH_PORT="${SSH_PORT:-22}"
fi

say "Packages"
export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get upgrade -yq
apt-get install -yq ufw unattended-upgrades rsync ca-certificates

say "Automatic security updates"
cat > /etc/apt/apt.conf.d/20auto-upgrades <<'EOF'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
APT::Periodic::AutocleanInterval "7";
EOF
systemctl enable --now unattended-upgrades >/dev/null

say "Users and folders"
if ! id gauntlet >/dev/null 2>&1; then
    useradd --system --home-dir /var/lib/gauntlet --shell /usr/sbin/nologin gauntlet
fi
if ! id "$ADMIN" >/dev/null 2>&1; then
    useradd --create-home --shell /bin/bash "$ADMIN"
fi
usermod -aG sudo,systemd-journal "$ADMIN"
install -d -m 700 -o "$ADMIN" -g "$ADMIN" "/home/$ADMIN/.ssh"
# Append root's keys (or --pubkey) without duplicating lines already there.
touch "/home/$ADMIN/.ssh/authorized_keys"
while IFS= read -r key; do
    [[ -z "$key" || "$key" == \#* ]] && continue
    grep -qxF "$key" "/home/$ADMIN/.ssh/authorized_keys" || printf '%s\n' "$key" >> "/home/$ADMIN/.ssh/authorized_keys"
done < "$PUBKEY"
chown "$ADMIN:$ADMIN" "/home/$ADMIN/.ssh/authorized_keys"
chmod 600 "/home/$ADMIN/.ssh/authorized_keys"

install -d -m 755 -o root -g root /opt/gauntlet
install -d -m 755 -o "$ADMIN" -g "$ADMIN" /opt/gauntlet/releases
install -d -m 750 -o gauntlet -g gauntlet /var/lib/gauntlet
install -d -m 750 -o root -g gauntlet /etc/gauntlet
# The admin user replaces the "current" symlink on deploy, so /opt/gauntlet is group-writable for it.
chgrp "$ADMIN" /opt/gauntlet
chmod 775 /opt/gauntlet

if [[ ! -f "/etc/gauntlet/$FIRST_PORT.env" ]]; then
    install -m 640 -o root -g gauntlet "$HERE/example.env" "/etc/gauntlet/$FIRST_PORT.env"
    echo "Created /etc/gauntlet/$FIRST_PORT.env from example.env. Set a password there if you want one."
fi
install -m 644 "$HERE/example.env" /etc/gauntlet/example.env
[[ -f "$HERE/example-lobby.env" ]] && install -m 644 "$HERE/example-lobby.env" /etc/gauntlet/example-lobby.env

if ! passwd -S "$ADMIN" 2>/dev/null | awk '{exit ($2 == "P") ? 0 : 1}'; then
    say "Choose a sudo password for $ADMIN (used for admin work; SSH logins use your key only)"
    passwd "$ADMIN"
fi

# deploy.sh runs these without a password prompt; nothing else is password-free.
cat > /etc/sudoers.d/gauntlet-deploy <<EOF
# Written by GAUNTLET setup.sh: what deploy.sh may run without a password.
$ADMIN ALL=(root) NOPASSWD: /usr/bin/systemctl restart gauntlet@*, /usr/bin/systemctl start gauntlet@*, /usr/bin/systemctl stop gauntlet@*, /usr/bin/systemctl enable gauntlet@*, /usr/bin/systemctl enable --now gauntlet@*, /usr/bin/systemctl reset-failed gauntlet@*, /usr/bin/systemctl daemon-reload
EOF
chmod 440 /etc/sudoers.d/gauntlet-deploy
visudo -cf /etc/sudoers.d/gauntlet-deploy >/dev/null || { rm -f /etc/sudoers.d/gauntlet-deploy; die "sudoers rule did not validate."; }

say "systemd unit and journal cap"
install -m 644 "$HERE/gauntlet@.service" /etc/systemd/system/gauntlet@.service
install -d /etc/systemd/journald.conf.d
cat > /etc/systemd/journald.conf.d/gauntlet.conf <<'EOF'
# Written by GAUNTLET setup.sh: keep the journal (and so the servers' logs) from filling the disk.
[Journal]
Storage=persistent
SystemMaxUse=1G
SystemMaxFileSize=100M
MaxRetentionSec=1month
EOF
systemctl restart systemd-journald
systemctl daemon-reload
# Enabled now; it starts for real once deploy.sh has uploaded a build.
systemctl enable "gauntlet@$FIRST_PORT" >/dev/null

say "Firewall: SSH on TCP $SSH_PORT, game on UDP $FIRST_PORT-$LAST_PORT, nothing else"
ufw default deny incoming >/dev/null
ufw default allow outgoing >/dev/null
ufw allow "$SSH_PORT/tcp" comment 'SSH' >/dev/null
ufw allow "$FIRST_PORT:$LAST_PORT/udp" comment 'GAUNTLET' >/dev/null
ufw --force enable >/dev/null
ufw status verbose

say "SSH hardening"
HOST_HINT="$(hostname -I 2>/dev/null | awk '{print $1}')"
cat <<EOF
Before root login and passwords are turned off, check that your key works for $ADMIN.
In a NEW terminal on your own machine (keep this one open), run:

    ssh -t -p $SSH_PORT $ADMIN@${HOST_HINT:-<your-vps-host>} 'sudo -v && echo LOGIN-OK'

It must print LOGIN-OK (sudo asks for the password you just chose).
EOF
if [[ $ASSUME_YES -ne 1 ]]; then
    read -r -p "Type YES once that worked (anything else stops here, nothing changed in SSH): " answer
    if [[ "$answer" != "YES" ]]; then
        echo "SSH left as it was. Run setup.sh again when the admin login works."
        exit 0
    fi
fi

cat > /etc/ssh/sshd_config.d/10-gauntlet.conf <<'EOF'
# Written by GAUNTLET setup.sh: keys only, no root login.
PermitRootLogin no
PasswordAuthentication no
KbdInteractiveAuthentication no
ChallengeResponseAuthentication no
PubkeyAuthentication yes
EOF
if ! sshd -t; then
    rm -f /etc/ssh/sshd_config.d/10-gauntlet.conf
    die "sshd rejected the new settings; removed them, SSH unchanged."
fi
# Ubuntu 22.04 names the unit ssh, others sshd; reload keeps open sessions.
systemctl reload ssh 2>/dev/null || systemctl reload sshd

say "Done"
cat <<EOF
From now on log in as:   ssh -p $SSH_PORT $ADMIN@${HOST_HINT:-<your-vps-host>}
Server settings:         /etc/gauntlet/$FIRST_PORT.env  (sudoedit, then: sudo systemctl restart gauntlet@$FIRST_PORT)
Next, on your own machine: Tools/Server/deploy.sh $ADMIN@${HOST_HINT:-<your-vps-host>}
EOF
