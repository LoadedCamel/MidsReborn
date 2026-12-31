# Historical picker evidence

These generated JSON files record what the transitional MHD version of Mids displayed in its special-power pickers. They are comparison evidence only; the database builder does not parse MHD and normal builds do not consume these files.

- `current-picker-inventory.json` is the neutral output of `MidsReborn export-mhd-picker-inventory` and includes source path, SHA-256, branch, and revision provenance.
- `current-picker-parity.json` records whether each historical placement has one exact stable-key match in the provider's current Omni export.

The former bootstrap utility used these inventories to create the initial exact draft catalog entries. That console-only utility is retired; these files are now checked-in provenance and regression evidence. Historical MHD evidence never proves present-day acquisition and cannot mark a provider catalog complete. Provider review in Database Builder must replace or supplement it with server source, official provider documentation, or recorded live verification.
