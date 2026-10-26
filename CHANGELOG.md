# Changelog

## 0.1.1

- The keyboard and mouse hooks now recover independently through regular renewal, including after long Windows uptime.
- The app list now hides documentation, website shortcuts, uninstallers, missing desktop targets and administrative utilities while retaining applications and games.
- Disabling automatic startup now preserves the scheduled task used for manual elevation, and updates retain the startup preference.
- A manual `--show` launch now waits for the elevated instance to become ready and forwards the request.
- Releasing a group outside the pinned area now cancels the drag.
- Dragging an already pinned app from the app list now places it exactly where its placeholder appears.
- Damaged layout collections now recover without dropping intact groups, and each original damaged file receives its own backup.
- Pressing Escape while renaming a group now cancels the rename without also closing the menu.
- Setup now reports a failed task registration or task start instead of silently finishing with a broken startup configuration.
- The test runner prints every test as file::name with its scenario and result.
