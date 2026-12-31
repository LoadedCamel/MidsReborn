# Provider planner catalogs

These strict, provider-specific YAML files describe player-facing planner intent. Omni exports remain authoritative for mechanics; the catalogs only route exact powers to planner surfaces or record reviewed exclusions and unsupported content.

Catalog entries never patch power mechanics. Acquisition-authoritative evidence is required before a catalog can be marked `complete`. Family policies may only be `dependency_only` or `intentionally_excluded`; they cannot make future child powers selectable automatically.

The three catalogs deliberately begin as drafts. Homecoming is bootstrapped with the exact current historical picker inventory (including its historical hero/villain Accolade routing) plus the reviewed Base Transporter exclusion. Rebirth and ThunderSpy remain empty drafts until equivalent evidence is prepared. Historical MHD picker inventories may bootstrap exact draft entries, but historical evidence alone cannot mark a provider complete. A maintainer must verify acquisition using provider server source, official provider documentation, or recorded live behavior.

Selectable and display-only entries require an exact `power:` key and planner surface. Unsupported and intentionally excluded player content is also recorded exactly, so every legitimate provider power is accounted for without silently exposing new children after a patch.

An exact `dependency_only` power entry retains a reviewed form or granted capability as a hidden mechanic. It creates no picker projection. Use it for one power when excluding the whole powerset would hide unrelated player choices. `expected_source_hash` pins an entry to the SHA-256 of its Omni JSON record; a changed source fails the Builder until a maintainer reviews and updates the decision. Catalog Review preserves this guard when editing an entry.

The Rebirth and ThunderSpy catalogs remain drafts. The exact current candidates still requiring acquisition and presentation decisions are listed in [the remaining-candidates inventory](../../../docs/4.0/audits/other-provider-schema9-remaining-2026-10-19.tsv).
