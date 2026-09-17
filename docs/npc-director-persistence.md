# NPC Director persistence

Every NPC definition requires a unique `id`. For definitions with a `<spawn>`, this is also the exact `Mob_ID` in the `Mob` table. Keep the ID stable: changing it creates a different mob.

Startup and `/npcdirector reload` bind existing world mobs by this ID. If the row is missing, the director inserts one using its XML appearance and spawn defaults. Existing rows keep their database values, including region, XYZ and heading. GMs can edit and save these mobs using `/mob`; reload does not reset their placement or appearance.

XML still controls director events and behavior. Definitions without `<spawn>` and encounter summons remain temporary actors. Removing a definition does not delete its persisted database row; remove obsolete mobs explicitly with the normal GM tools.
