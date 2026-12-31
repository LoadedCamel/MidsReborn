# Legacy compatibility inputs

These files are historical builder inputs, not runtime Mids databases.

`Homecoming/LegacyLoadMap.snapshot` is the source-backed, pipe-delimited lookup table used when opening character-build files that stored old numeric indexes or names. It does not describe current database scope and never causes a power, pet, entity, enhancement, or powerset to be imported.

The unchanged rows are copied into the Homecoming package as translation metadata. A row is exercised only when an imported build references its index or exact historical identity. Reviewed provider renames and exact corrections belong in `../../DatabaseBuilderRules/homecoming.yaml`; do not edit generated package mappings or `ArchivedRuntimeDatabases/Homecoming/LegacyLoadMap.mhd`.

`ArchivedRuntimeDatabases/` preserves the old source-tree database, MHD, JSON,
and placeholder files for historical inspection. They are not current runtime
bundles and must not be copied into an installation.
