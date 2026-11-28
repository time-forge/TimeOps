# The master key (desktop)

TimeOps encrypts every secret it stores (SSH keys, tokens, passwords). The keys that do it live in the database,
encrypted with the **master key**. The desktop app creates that key on its first start and keeps it in the system's
credential store:

- macOS: the **Keychain**, item `dev.timeops.desktop` / `master-key` (Keychain Access → login).
- Linux: the **Secret Service** (GNOME Keyring / KWallet), attributes `service=dev.timeops.desktop`, `username=master-key`, `target=default`.

The database alone, or a backup of it, decrypts nothing without that key.

## Keep a copy

**TimeOps → Show Master Key…** shows the key (44 characters) after a warning. Save it in your password manager,
apart from the database and its backups. You need it to restore a backup on another computer or after reinstalling
the system.

## Restore

When the Keychain or Secret Service lost the key (new computer, reset login keychain), TimeOps stops with *Master key
missing* instead of creating a new key, which would make every stored secret unreadable. Put the saved key back,
then start TimeOps:

```bash
# macOS: -w last, without a value, makes `security` ask for the key (paste it; it is not echoed)
security add-generic-password -U -s dev.timeops.desktop -a master-key -w
# Linux (libsecret-tools): secret-tool asks for the key itself
secret-tool store --label='TimeOps master key' service dev.timeops.desktop username master-key target default application rust-keyring
```

Never type the key as a command argument: it would stay in the shell history and show in `ps`.

No copy of the key? The stored secrets are lost. Move `timeops.db` away and start TimeOps: it creates a new database
and key; enter the secrets again.
