-- The Three Sisters now reuses epic-midgard-coplin-alfevson.
-- Remove the persisted row created by the retired duplicate Director definition.
DELETE FROM mob
WHERE Mob_ID = 'epic-midgard-mystic-coplin'
  AND Name = 'Coplin Alfevson'
  AND Region = 240;
