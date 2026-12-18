# Plesk MSSQL Backup

**Scheduled SQL Server backups for Plesk shared hosting. No server admin access required.**

**The problem:** you want to schedule an MSSQL backup on Plesk shared hosting, but your database user has no `BACKUP DATABASE` permission and you cannot reach the server's disk. Plesk can export a native dump, but **Export Dump** is a manual job, one database at a time.

**The solution:** this free Windows app automates Export Dump, the feature your hosting account already has. It signs in to Plesk with Microsoft Edge (through [Playwright](https://playwright.dev/dotnet/)), downloads a **real SQL Server backup (`.bak`)** of each database, checks the file, and keeps a history. It works on a schedule, for as many servers and databases as you like.

> This is an independent project. It is not affiliated with or endorsed by Plesk, Microsoft or Google.
> Use it only with hosting accounts you are allowed to manage.

![Backup history](docs/images/history.png)

## Features

- Many Plesk servers and databases, with one sign-in per server
- Every file is checked: it must contain a native SQL Server backup
- An interrupted or partial download is never saved as a backup, and existing copies stay when a new backup fails
- Plans: daily, weekly or monthly, at one or more times, even when the app is closed
- Automatic retries. If only an upload failed, only the upload is repeated
- Optional uploads to **Google Drive** and **FTP** (one shared FTP, or one per server)
- Optional clean-up that keeps the newest N copies per database and destination
- Optional e-mail on failure, and a daily or weekly summary
- English and Arabic interface

| Databases | Plans |
|---|---|
| ![Databases](docs/images/databases.png) | ![Plans](docs/images/plans.png) |

## Requirements

- Windows 10 or 11, 64-bit, with Microsoft Edge
- A Plesk for Windows account whose database page has the **Export Dump** option
- To build from source: the [.NET SDK](https://dotnet.microsoft.com/download) 8 or newer

## Install

**Download:** get the zip from the Releases page, extract it to a folder you can write to (for example `D:\PleskBackup`, not `Program Files`), and run `PleskBackup.exe`. The exe is not code-signed, so Windows SmartScreen may show a warning.

**Build it yourself:** clone the repository and run `PleskBackup\run.bat`. It builds to `PleskBackup\bin\app` and starts the app.

## Quick start

1. **Servers** → enter a name, the Plesk address (such as `https://plesk.example.com:8443`), user name and password. Press **Save**, then **Test sign-in**. If the certificate of the server is not trusted, the app shows it and asks you.
2. **Find the dump page.** In Plesk, open your database, press **Export Dump**, and copy the address of that page. It looks like this and must end with `/dump`:

   ```
   https://plesk.example.com:8443/smb/database/list/123/456/dump
   ```

3. **Databases** → choose the server, enter the database name, paste the address, and press **Save**.
4. Select the database and press **Back up selected now**.

Files are saved as zip files in `backup folder\server\database`. Choose the folder under **Settings**.

Plesk also leaves a copy of each dump in the home directory of the hosting account. The app gives it a fixed name, `<database>_PleskBackup.zip`, so each backup replaces the last one there instead of filling the account.

To restore, extract the zip and restore the backup inside it with SQL Server Management Studio. Try a restore now and then: a backup you have never restored is not proven.

## Schedule

1. Open **Plans & schedule** and adjust one of the starter plans, or add your own.
2. On **Databases**, choose a plan for each database.
3. Press **Turn schedule on**.

This creates two Windows tasks for your user: one checks every 15 minutes for work that is due or was missed, the other may wake the PC from sleep at the planned times. Stay signed in to Windows; a locked screen is fine. If the PC was off, the missed backup runs after you sign in again.

**Delete old copies automatically** is off for every plan until you turn it on. Deleting from the PC or FTP is permanent; Drive copies go to the trash. Only files this app created are deleted.

## Google Drive (optional)

You use your own Google Cloud project, so nobody else is involved.

1. In the [Google Cloud console](https://console.cloud.google.com/), create a project and enable the **Google Drive API**.
2. Set up the OAuth consent screen with the audience **External**.
3. Publish the app (**In production**). In *Testing*, Google ends the connection after 7 days. Google may ask for a home page and a privacy policy address. If you upload a logo, Google asks for verification.
4. Create an OAuth client of type **Desktop app** and download its JSON file.
5. In the app, open **Settings**, turn on Google Drive, press **Choose client_secret.json...**, then **Connect Google Drive**.

Delete the downloaded JSON file afterwards; the app keeps an encrypted copy. The app asks only for the `drive.file` permission, so it can see only the files and folders it created.

## FTP (optional)

Set one shared FTP under **Settings**, or a separate one for each server under **Servers**. Use a machine other than the Plesk server itself, otherwise one failure can take both the database and its backup.

## E-mail (optional)

Any SMTP server with STARTTLS on port 587 works. Gmail needs an [App Password](https://myaccount.google.com/apppasswords).

## Command line

```
PleskBackup.exe --run all      back up all active databases
PleskBackup.exe --run 3,5      back up the databases with these Ids
PleskBackup.exe --due          run only what is due (used by the schedule)
```

## Security

- Passwords, FTP and SMTP details, and the Google client file and token are encrypted with Windows DPAPI. Only the same Windows user on the same PC can decrypt them, so after moving to another PC you have to enter them again.
- Everything stays in the `data` folder beside the exe. There is no telemetry.
- **The backup files themselves are not encrypted.** Protect the folders they are stored in.
- **Plesk and FTP certificates are verified.** If a certificate is self-signed or made for another name, the app refuses to connect until you review its fingerprint and approve it with **Test sign-in** or **Test FTP**. If the server later presents a different certificate that is not valid either, the app stops before sending the password. Scheduled backups never approve anything.
- **Plesk addresses must start with `https://`.**
- **FTP without encryption is refused** unless you turn on **Allow FTP without encryption** for that FTP. With it on, the password and the backup can be read on the way.

## Known limits

- The app follows the Plesk pages, so a Plesk update can break it. Please open an issue if that happens.
- English Plesk panels are the tested case. For other languages the app relies on the page layout, and stops with a clear message if it is not sure. If that happens, set the interface language of that Plesk account to English.
- Accounts with two-factor sign-in are not supported.
- Manual and scheduled backups, Drive and FTP uploads, and a restore have been done with real servers. Waking the PC, e-mail and the clean-up of old copies have so far been tested only against simulated servers.

## FAQ

**A backup failed. Where do I look?** The error is in the history. Logs and a screenshot of the Plesk page are in the `logs` folder beside the exe. Screenshots may show account details, so check them before sharing. Files there are deleted after 30 days.

**"The certificate is not the one you approved".** The server probably renewed a self-signed certificate. Press the Test button, compare the fingerprint with your hosting company if you are not sure, and approve it.

**It times out on a large database.** Raise **Longest wait per database** under **Settings**.

**I want to watch what it does.** Turn on **Show the browser while running** under **Settings**.

**Does it work with MySQL?** No. It accepts only native SQL Server backups.

## License

[MIT](LICENSE) © 2026 Kamal Shalaby
