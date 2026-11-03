/**
 * The 1.127 client passes the selected /effects label to its chat formatter,
 * but the fallback template contains the literal "setGroup". Replacing that
 * literal with a format placeholder restores the intended dynamic message.
 */
export const SPELL_EFFECTS_DISPLAY_MESSAGE_VA = 0x0093ff7d;
export const SPELL_EFFECTS_DISPLAY_MESSAGE_EXPECTED = Uint8Array.from([
  0x73, 0x65, 0x74, 0x47, 0x72, 0x6f, 0x75, 0x70,
]);
export const SPELL_EFFECTS_DISPLAY_MESSAGE_PATCHED = Uint8Array.from([
  0x25, 0x73, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
]);
