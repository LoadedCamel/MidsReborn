# Historical character-build index layouts

These compressed catalogs are build-time evidence used to translate static indexes stored by old character-build files. They are not runtime MHD databases and they never seed current provider content.

The embedded `identities.csv.gz` records release-specific historical power and
enhancement identities. `release-sources.csv` identifies their source revisions
and hashes. Database Builder consumes both through `HistoricalTranslationCatalog`.
These checked-in inputs are not regenerated during normal Builder builds.

Sources:

- Homecoming lineage: the original MxD 1.9.2 `I12.mhd` and `EnhDB.mhd`, followed by every recoverable tagged Mids release from 2.6.0.5 through 3.8.0.0.
- Homecoming 3.4.7: all five repository revisions were retained because the build tag itself does not identify the database revision precisely.
- Rebirth lineage: every recoverable provider database beginning with the 3.4.5 release line.

The original MxD 1.9.2 layout is marked as the conservative baseline for older Homecoming-lineage build tags. A coarse or missing build version is never allowed to guess: a static index resolves only when every selected historical layout that defines it agrees on the old UID.

The static-index epoch inventory ends with the last recoverable index-based release database (3.8.0.0). Current 4.0 `.mbd` character builds serialize stable package keys and full UIDs for powers, subpowers, enhancements, archetypes, and powersets; they therefore use exact UID/provider-alias translations rather than a database-array epoch. The current working-tree `I12.mhd` and `EnhDB.mhd` remain comparison evidence and are not treated as another legacy static-index layout.

The immutable source artifacts were converted by the retired historical extraction tooling and grouped by exact power/enhancement layout digests. Consecutive releases with byte-equivalent index identities share one epoch. The generated bundles are embedded into Database Builder so development and signed-release builds compile identical compatibility metadata. Regenerating these bootstrap artifacts requires a deliberate maintenance change; it is not part of the interactive builder workflow.

Current inventory:

- Homecoming: 22 distinct layout epochs, 38 source/release observations, and 57 normalized version aliases.
- Rebirth: 3 distinct layout epochs, 18 source/release observations, and 26 version aliases.
- ThunderSpy: no historical Mids provider database was found in the examined release lineage; exact manually reviewed UID translations remain available, but no static-index epoch is claimed.
