# Servers: requirements

TimeOps manages a server over SSH, with nothing installed on it. A server you add under **Servers → Add server** needs:

| What | Needed |
|---|---|
| Operating system | Linux, 64-bit. The built-in provisioning profiles support Ubuntu and Debian |
| SSH server | OpenSSH 7.4 or newer: Ubuntu 18.04, Debian 9, RHEL / CentOS 7 and later all have it |
| Server's host key | Ed25519, ECDSA, or RSA of at least 2048 bits |
| Your login key | Ed25519 (recommended), ECDSA, or RSA of at least 2048 bits. A password works too |

TimeOps only uses current SSH algorithms. It refuses SHA-1 key exchanges and signatures, CBC and 3DES ciphers, and
SHA-1 message checks, which very old servers still use.

Check a server from a shell on it:

```bash
ssh -V                                                   # OpenSSH_7.4 or higher
for f in /etc/ssh/ssh_host_*_key.pub; do ssh-keygen -l -f "$f"; done   # RSA lines must start with 2048 or more
```

## Test connection fails on an old server

**"The server's RSA host key is shorter than 2048 bits":** give the server a new host key, then trust the new
fingerprint in TimeOps:

```bash
sudo ssh-keygen -t ed25519 -N '' -f /etc/ssh/ssh_host_ed25519_key   # answer "y" if it asks to overwrite
sudo systemctl restart ssh        # sshd on RHEL
```

**"RSA keys need at least 2048 bits"** when you save an SSH key: create a new key and add its public part to the
server's `~/.ssh/authorized_keys`:

```bash
ssh-keygen -t ed25519
```

**"No matching ... found"** (key exchange, cipher or MAC): the server offers only old algorithms. Update OpenSSH, or
move to a supported release of its Linux distribution. Settings in `/etc/ssh/sshd_config` that list only old
algorithms (`Ciphers`, `MACs`, `KexAlgorithms`) cause it too: remove those lines and restart SSH.

For a server that TimeOps reaches only over IPv6, see [Troubleshooting](server/troubleshooting.md).
