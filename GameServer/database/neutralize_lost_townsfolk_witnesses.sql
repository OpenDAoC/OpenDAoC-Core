-- These legacy Siabra witnesses must be interactable before quest combat begins.
START TRANSACTION;
UPDATE mob SET AggroLevel = 0
WHERE Realm = 0 AND AggroLevel <> 0
  AND Mob_ID IN ('93103d72-a6a7-4923-846f-64a33b5cf0a9','3e288b53-0b96-4f2f-b0e8-575a221d753f','6cd0e50f-8b66-46a1-a116-03e63b47aad2');
COMMIT;
SELECT Mob_ID, Name, Region, Realm, AggroLevel, AggroRange FROM mob
WHERE Mob_ID IN ('93103d72-a6a7-4923-846f-64a33b5cf0a9','3e288b53-0b96-4f2f-b0e8-575a221d753f','6cd0e50f-8b66-46a1-a116-03e63b47aad2') ORDER BY Name;
