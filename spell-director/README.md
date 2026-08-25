# Spell Director

Standalone definitions use filenames ending in `.spell.xml`. A file may contain one `<spell>` root or a `<spells>` root containing several spells. The same `<spells>` block can be placed directly inside an NPC Director `<npc>` or Quest Director `<quest>`.

Spell attributes mirror the configurable `Spell`/`DbSpell` surface. No numeric ID is required: a stable runtime ID is generated from `key`, which itself defaults to `name`. Use an explicit, globally unique `key` when names may repeat. Times (`duration`, `castTime`, `recastDelay`) retain the database spell units and are converted by `Spell` in the normal way; `frequency` uses the database tick unit. Long text may be written in `description` and `message1` through `message4` child elements. Arbitrary `Spell.CustomParamsDictionary` values use `<params><param name="..." value="..." /></params>`.

Only `visibility="live"` spells are registered. Director IDs may not collide with database or other scripted spells. Reloads replace the complete director-owned spell set atomically. Use `/spelldirector reload` or `/spelldirector status` in game.

Embedded example:

```xml
<spells>
  <spell key="encounter-bolt" name="Encounter Bolt" level="20" type="DirectDamage" target="ENEMY"
         damage="125" damageType="10" range="1500" castTime="2.5">
    <description>A spell owned by this NPC or quest director.</description>
  </spell>
</spells>
```

NPC actions reference the authored key: `<cast spell="encounter-bolt" target="current-target" />`. Existing database spells remain available through `<cast spellId="1234" />`.
