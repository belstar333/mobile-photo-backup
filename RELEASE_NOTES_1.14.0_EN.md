# Mobile Photo Backup 1.14.0 — English Release

This is the first distribution package prepared specifically for English-speaking users. The application itself remains bilingual and can switch between English and Korean under Settings.

## What is included

- English-first startup and an English launcher
- English installation and connection guide
- iPhone/iPad AFC and PTP backup
- Android ADB Pull and MTP backup
- PC-to-Android ADB Push
- PC-to-iPhone/iPad sync-folder preparation
- Multiple-folder selection for PC-to-phone transfers
- Search by file name, folder, or path with bulk selection of visible results
- Resume journal, `.partial` handling, duplicate detection, and optional SHA-256 verification

## Fixes in 1.14.0

- Fixed Android ADB Push destinations containing spaces, such as `Pictures/PC Import`.
- Added safe handling for remote file names and paths during size checks, rename operations, hash verification, and media scanning.
- Added multi-folder selection with recursive media discovery and duplicate-source suppression.

## Known limitations

- Apple backup requires Apple Mobile Device drivers supplied by Apple Devices or iTunes.
- Android ADB operations require USB debugging and RSA authorization.
- Files currently being transferred through ADB or PTP may restart from the beginning after disconnection; completed files remain resumable/skippable.
- The release is currently unsigned and Windows SmartScreen may display an unknown-publisher warning.

Build verification: Release build completed with zero warnings and zero errors; all 15 self-tests passed.

