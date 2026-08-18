# Discord group finder

The group finder runs inside the existing Blackthorn Discord gateway and uses the configured `discord_bot_token`. The token must remain in server properties; never expose it to a launcher, website response, or log.

## Required server properties

```text
discord_group_finder_enabled = true
discord_guild_id = <Discord server ID>
discord_bot_token = <bot token>
discord_lfg_channel_id = <recruitment text channel ID>
```

Optional properties:

```text
discord_lfg_voice_category_id = <temporary voice category ID>
discord_lfg_moderator_role_id = <moderator role ID>
discord_lfg_default_capacity = 8
discord_lfg_expiry_minutes = 180
discord_lfg_destinations = Emain Macha,Hadrian's Wall,Odin's Gate,...
```

Per-guild values can instead be stored in `discord_group_finder_config`; a row overrides the corresponding server-property defaults.

## Discord permissions

Invite the existing bot application with the `applications.commands` scope. It needs View Channels, Send Messages, Read Message History, and Use Application Commands in the LFG channel. Temporary voice channels additionally require Manage Channels and Manage Roles in the configured category.

Commands are registered to `discord_guild_id` when the gateway becomes ready. Guild-scoped registration makes configuration changes appear immediately. Open groups, members, message IDs, expiry timestamps, and reconciliation state are persisted in the database and recovered after restart.

## Creating a scheduled group

`/group create` asks for activity, destination, realm, role, level range, and whether to create temporary voice. The modal then provides native date and hour selects for the next three weeks—no manual timestamp entry. The recruitment card renders the result as Discord-local time plus a live relative countdown.
