# Homecoming 3.8 seed

`I12.mhd` and `EnhDB.mhd` are the pinned Homecoming database from Mids 3.8.0.0.
`catalog-seed-v1.json.gz` was extracted from that exact pair with the 3.8 reader
at the source commit recorded in `seed.json`. The manifest hashes all three
files. The extracted catalog contains 10,986 power rows and 1,345 enhancement
rows, including their original static indexes and power planner metadata.

On the first Homecoming build, choose **Seed Homecoming from 3.8 once** to match
current Omni identities to this seed's historical static indexes. The current
checked-in Homecoming `.mrbdb` was built before this seed and is not an index
baseline. Builder will refuse to reuse it without that first-build choice.
The seed does not copy old MHD effects or power locations: current Omni supplies
the full current definitions. Reviewed, version-scoped build translations handle
reused old UIDs and exact renamed or moved identities.

Once the seeded package has been validated and written, later builds use that
package's current identities and reserved index boundaries. They replace its
power and enhancement definitions from current Omni and keep indexes only for
matching identities; retired indexes remain reserved. They do not read this seed
again. A provider without a historical seed starts from Omni with new indexes.
Back up the prior package before the first replacement and keep it until the
new package has passed runtime verification.

The merge uses these field owners:

| Seed fields | Current output policy |
|---|---|
| `StaticIndex`, power `FullName`, enhancement `UID` | Match the proven 3.8 identity or reviewed move. Preserve its index, including gaps. Current Omni supplies the resulting identity and location. |
| `AlwaysToggle` | Carry a true default only when the reviewed old index now belongs to a selectable Toggle. Auto powers already default on through build rules. Current planner controls set their own state. |
| `ClickBuff`, `VariableEnabled`, `VariableOverride`, `VariableName`, `VariableMin`, `VariableMax`, `VariableStart` | Compare as historical planner evidence. Current effects, typed local inputs, and reviewed Builder rules determine these values; old numeric bounds and flags are not copied. |
| `InherentType`, `DisplayLocation`, `SortOverride`, `IncludeFlag` | Current powerset placement, inherent rules, and planner projections own visibility and order. Old grid positions are not copied. |
| `AbsorbSummonEffects`, `AbsorbSummonAttributes`, `ForcedClass` | Current summon links, entities, and actor classes own pet behavior. Old pet assumptions are not copied. |
| `BoostBoostable`, `BoostUsePlayerLevel` | Current Omni boost information owns enhancement behavior. |
| `ShowSummonAnyway`, `SkipMax` | Retained as historical evidence; the current runtime has no gameplay reader for these editor flags. |
| Power `DisplayName`, enhancement `Name`, `ShortName`, `UIDSet` | Current Omni and reviewed presentation rules supply current names and set membership. |

This field policy prevents an old planner flag from silently replacing a new
mechanic. A value that still needs a planner correction belongs in a reviewed,
source-guarded Builder rule. The old metadata remains available for comparison.

`new-content-indexes-v1.json` pins first-seed identities without a proven 3.8
index (1,282 powers and 869 enhancements). These indexes are above the entire old
range, including gaps. On the first seeded build, Builder rejects a current
identity missing from this reviewed registry. On later builds, a new identity
receives an index above the package's reserved boundary. Do not reuse an index
when a power leaves the current source. Review a rename or move before publishing,
so the same power choice keeps its index.

Keep the old MHD pair and its extract together; editing the compressed file or
generated package is not a correction workflow.
