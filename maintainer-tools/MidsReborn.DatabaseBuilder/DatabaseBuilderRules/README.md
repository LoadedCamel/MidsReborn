# Database builder rules

These YAML files contain reviewed information that cannot be selected or modeled safely from the Omni export alone. They are not databases, and Mids never reads them. The builder applies them while creating a provider's `.mrbdb` package.

## Files

- `shared.yaml`: planner behavior proven correct for Homecoming, Rebirth, and ThunderSpy. It starts empty and cannot contain provider facts or waivers.
- `homecoming.yaml`, `rebirth.yaml`, and `thunderspy.yaml`: facts, planner behavior, legacy compatibility corrections, and waivers for exactly one provider.

## Fields in plain language

- `schema_version`: which rule-file layout the builder expects. It is currently `2`.
- `scope`: which provider may use the file.
- `provider_facts`: real game behavior missing from Omni's structured fields. A fact needs evidence and is temporary until Omni exports the named replacement field.
- `planner_overrides`: changes needed only because Mids is a static planner, such as a planner-only power, an exact source correction, a second UI projection, or a reviewed provider alias.
- `legacy_compatibility`: Homecoming-only reviewed aliases, row corrections, and intentional-unmapped decisions for old character builds. These never make content selectable.
- `waivers`: approval to ignore one exact diagnostic after proving it cannot affect calculations. A waiver cannot hide broken references, rule conflicts, or unsafe slot schedules.

Player-facing Accolade, Temporary, Prestige, Day Job, Incarnate, and similar routing belongs in the provider catalog under `DatabaseBuilderCatalogs`, never in rules.

## Evidence fields

- `omni_source_path`: the source record, relative to that provider's `current` folder.
- `expected_source_hash`: SHA-256 of the exact source record that was reviewed. If Omni changes it, the rule becomes stale and the build stops for review.
- `server_semantic_reference`: where server behavior was checked. It explains semantics; Omni remains the provider-data input.
- `reason`: a plain-language explanation of the rule.
- `temporary_until_omni_field`: the structured Omni field that will supersede the fact.

## Reviewing a stale rule

Open the failed run in Builder **Diagnostics**, select its `MRBRULE001` row, and
open **Source**. Builder compares every JSON field in the current record with
an export record matching the rule's reviewed hash. It searches its local
reviewed-source cache and sibling or archived provider exports. Successful
package builds archive guarded source records under the user's local application
data for later reviews; this cache is not part of the game database.

If no matching reviewed record is available, Builder says so. A hash cannot
reconstruct the old source: restore a copy of the reviewed export beside the
provider's `current` folder, then inspect the diagnostic again. Check every
changed field and the rule's intended mechanic before changing or removing a
guard. The comparison never approves a rule or silently replaces its hash.

## Application order

1. Import the provider's Omni export.
2. Apply provider facts.
3. Apply shared planner overrides.
4. Apply provider planner overrides.
5. Load exact provider catalog intent.
6. Compute playable scope and mechanical dependencies.
7. Add hidden legacy compatibility closure.
8. Validate the resulting package.
9. Apply exact approved diagnostic waivers.

There is no general "last rule wins" behavior. Conflicting rules fail the build.
