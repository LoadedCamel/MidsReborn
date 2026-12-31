# Provider databases

This is the source location for official provider bundles, separate from the
Mids application project. Each provider gets its own directory containing its
`.mrbdb` and companion `Assets/` images. Database Builder writes validated
development bundles here in IDE mode. Rebirth and ThunderSpy have placeholder
directories until their current 4.0 bundles are ready; old-schema databases
are not treated as current bundles.

Visual Studio Debug and Release builds copy the committed Homecoming bundle
into the test installation's `providers/homecoming/current/` directory. The
application runs from `current/`. This gives local testing the installed layout
without putting provider data inside the application project or app package.

The committed Homecoming bundle is for local testing. A public provider update
requires a validated, non-development bundle from Database Builder. The
[Packager](../maintainer-tools/MidsReborn.Packager/) verifies that bundle and
its assets, then creates a separate provider `.mru`. Provider databases are
not signed separately; the published update manifest is signed, and the updater
verifies downloaded package hashes. Application packages contain no provider
database.
