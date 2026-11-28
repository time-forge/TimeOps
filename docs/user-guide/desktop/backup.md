# Back up the desktop app

Everything TimeOps keeps is the database (`timeops.db`, paths in [install](install.md#first-start)) and the master key
([master key](master-key.md)). The Git cache is rebuilt on demand.

## Back up

While TimeOps runs, take a consistent copy with `sqlite3` (macOS has it; Linux: `sudo apt install sqlite3`):

```bash
# macOS
sqlite3 ~/Library/Application\ Support/TimeOps/timeops.db "VACUUM INTO '$HOME/timeops-backup.db'"
# Linux
sqlite3 ~/.local/share/TimeOps/timeops.db "VACUUM INTO '$HOME/timeops-backup.db'"
```

Never `cp` the file while TimeOps runs: recent changes may still be in `timeops.db-wal`. With TimeOps quit, copying
`timeops.db` is fine.

The backup holds the encrypted key ring: keep it apart from the master key, and encrypt it when it leaves the machine
(see the [server backup guide](../backup.md) for tools).

## Restore

1. Quit TimeOps.
2. Replace `timeops.db` with the backup (or a `timeops.db.bak-<version>` copy made before an update) and delete
   `timeops.db-wal` / `timeops.db-shm` next to it if they exist.
3. On another computer, put the master key of that database into its Keychain / Secret Service first
   ([restore the key](master-key.md#restore)).
4. Start TimeOps.
