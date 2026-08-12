# Mobile Photo Backup

Mobile Photo Backup is a Windows desktop application for backing up photos and videos from iPhone, iPad, and Android devices. It also sends PC media files to Android phones and prepares Apple-compatible sync folders for iPhone and iPad.

## Highlights

- iPhone and iPad original-media backup through AFC
- Optional PTP supplemental backup for files not exposed through AFC
- Android backup through ADB Pull or Windows MTP
- Resume-safe transfers with `.partial` files and a backup journal
- Incremental backup that skips files already completed
- Optional SHA-256 verification
- Photo, video, AAE/XMP sidecar, and Live Photo component support
- File preview, filtering, selection, progress, transfer speed, and estimated time remaining
- Send multiple PC files or multiple folders to a phone
- English and Korean UI, with Simple and Advanced modes

## System requirements

- Windows 10 or Windows 11, 64-bit
- USB cable suitable for data transfer
- No separate .NET installation is required

For iPhone or iPad backup, install **Apple Devices** from Microsoft Store or Apple's official iTunes for Windows. Unlock the device and select **Trust This Computer** when prompted.

For Android ADB Pull or ADB Push, enable **Developer options → USB debugging**, connect the phone, and approve the RSA authorization prompt. ADB and its required files are included in this package. Android MTP backup does not require USB debugging; select **File transfer** as the phone's USB mode.

## Getting started

1. Extract the entire ZIP archive. Do not move only the EXE file.
2. Run `Start Mobile Photo Backup (English).cmd`, or run `iPhonePhotoBackup.exe` directly.
3. Choose Apple Backup, Android Backup, or PC → Phone from the left navigation.
4. Connect and unlock the device, refresh the device list, and choose a destination folder.
5. Review the selected files and start the transfer.

The English launcher forces the English interface. You can change the language at any time under **Settings → Language**.

## PC to phone

- Use **Add files** to select multiple individual files.
- Use **Add folders** and hold Ctrl or Shift to select several folders at once.
- Supported media files inside all selected folders and their subfolders are added to one queue.
- Duplicate source paths are added only once.
- Android transfer uses ADB Push and requires USB debugging.
- iPhone and iPad transfer uses an iCloud Photos upload folder or an Apple Devices photo-sync folder; Windows cannot safely write directly into the iOS Photos library through AFC.

## Important notes

- Keep the device unlocked during initial detection and authorization.
- iCloud-optimized originals that are not downloaded to the iPhone may not appear in AFC.
- MTP performance depends heavily on the phone and Windows media-transfer implementation.
- AAE files contain Apple Photos non-destructive edit information. They are useful when preserved with their matching originals but may not be used by ordinary Windows image viewers.
- This beta software should not be the only copy of important data. Verify file counts and sizes after the first backup.

## Privacy

Media is transferred directly between the connected device and the selected PC storage. The application does not require an online account or upload backup files to an application-operated server.

## Third-party components

The distribution includes Google Android SDK Platform-Tools and native libraries used for Apple device communication. Their notices and licenses are included in the package.

