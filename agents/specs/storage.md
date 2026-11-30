# Storage

Everything is a JSON document or an append-only JSON-lines log, addressed by name. There is no database.

- **Names** are relative paths of letters, digits, `.`, `_` and `-`. Anything that could leave the store is refused.
- **Documents** are read with a version tag. They are created only if absent, or replaced only if the tag still matches. There is no unconditional write.
- **Updates** take a change function. When another writer got there first, the document is read again and the change re-applied, so a change function may run more than once and must have no side effects.
- **Logs** are only appended to. Every record has an ID; a repeated ID is one record, with the latest content in the first place. A line cut off by a crash is ignored and never affects the next record.
- **Listing** returns names by prefix in name order.

On the laptop documents are files in a folder (`Storage:Folder`), safe across processes on one machine.

In Azure (`Storage:Blob`, a container address) documents are block blobs and logs append blobs, reached with the managed identity. Both implementations pass the same tests. Blob versioning keeps replaced documents for 14 days; it does not cover appends.

**Leases** are named and last 15 to 60 seconds. One holder at a time; a holder renews; a lease left by a crash expires, and its old holder cannot renew it.
