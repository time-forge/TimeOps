# Files on a server

Browse a server's files, upload, download, rename and delete them from the browser, over SFTP.

## Open it

1. Open **Files** in the menu and choose a server. (Or open a server and press **Files**.)
2. You start in the home folder of the server's SSH user. Click a folder to open it; the path above the list takes you
   back.

Use the list next to the title to switch to another server.

## What you can do

- **Upload**: press **Upload** or drop files on the list. A file of the same name is replaced only after you confirm. Keep
  the page open: leaving it, or switching servers, cancels uploads that are not finished. Folders cannot be uploaded.
- **Download**: the menu at the end of a row.
- **New folder**, **Rename**, **Delete**: deleting a folder deletes everything in it, so you type its name first. Deleting a
  link leaves the file it points to.

The largest upload is 2 GB unless your admin changed it (`ServerFiles:MaxUploadMegabytes`). A proxy in front of TimeOps may
allow less.

## "Permission denied"

TimeOps has exactly the rights of the SSH user shown under the title. A normal user can usually write to its home folder
and `/tmp`, not to `/etc` or `/opt`. To replace a file, it must also be able to create files in that
folder. There is no sudo on this page. Either:

- upload to the home folder, then move the file with `sudo` in the server's **Terminal**, or
- give the user the folder: `sudo chown deploy /opt/app`.

## "The server does not offer SFTP"

SFTP is turned off in the server's SSH settings. Add this line to `/etc/ssh/sshd_config` and restart the SSH service:

```
Subsystem sftp internal-sftp
```

Uploads, downloads, renames and deletes are in the [audit log](audit-log.md).
