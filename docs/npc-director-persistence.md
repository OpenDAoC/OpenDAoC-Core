# NPC Director persistence

Every NPC definition requires a unique `id`. For definitions with a `<spawn>`, this is also the exact `Mob_ID` in the `Mob` table. Keep the ID stable: changing it creates a different mob.

Startup and `/npcdirector reload` bind existing world mobs by this ID. The stable XML ID is matched to the exact `Mob.ObjectId`/`Mob_ID` row. For fixed `<spawn>` definitions, XML is authoritative for every field represented by the definition: name, guild, model, level, size, realm, speed, flags, aggro, respawn interval, equipment declarations, and spawn region/coordinates. Those values are written to the matching row and applied to the live NPC. GM edits to those fields are therefore replaced by the next startup or reload. Database-only fields that are not represented in NPC Director XML remain unchanged.

XML still controls director events and behavior. Definitions without `<spawn>` and encounter summons remain temporary actors. Definitions marked `draft` or `archived` are not runtime NPCs; startup and reload remove any matching fixed-spawn world object and its director-owned `Mob` row. Removing a definition entirely still does not delete its persisted database row; remove obsolete mobs explicitly with the normal GM tools.
