# Realm oath and automatic standing rewards

Swearing loyalty grants `/loyalist` immediately, without a standing-rank reward.
Existing sworn accounts receive the same entitlement when their standing cache
is loaded. Forsaking the oath removes it. Membership applies only in the sworn
realm; neutral and flexible standing do not grant membership, regardless of rank.
The existing forum group check uses this same entitlement.

A successful oath announces `[Loyalist] <character> has pledged allegiance to
<realm>!` to the character and other online members of that realm's channel.
Failed or repeated oath attempts do not announce anything. Ordinary messages
retain the existing mute, spam and ignore checks; pledge announcements are server
notifications delivered to all online channel members.

| Automatic reward | Unlock |
| --- | --- |
| Loyalist Chat | Realm oath |
| Standing Merchant | Rank VI |
| Extra Account Vault | Rank VII |
| Royal Realm Cosmetics | Rank VIII |

Ranks I–V, standing thresholds and selectable rewards are unchanged. Existing
bonus IDs are preserved; Royal Realm Cosmetics adds ID 35.

## Future cosmetics stock

The standing merchant recognizes future item templates whose IDs start with
`royal_realm_cosmetic_`. Its purchase handler requires Royal Realm Cosmetics in
addition to normal standing-merchant access, before charging currency or adding
items. Final skins still need their templates, prices and merchant stock authored.
This change adds no cosmetic templates, models, trade-list entries or client
assets. Existing realm guard cloaks remain ordinary standing-merchant stock.
