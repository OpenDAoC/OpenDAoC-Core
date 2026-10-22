-- Fix throwing knives showing nothing in hand, playing melee animations and not lighting the ranged slot.
-- Every throwing knife template used model 1 ("briton dagger"), whose objects.csv combat stance is 1 (one-hand melee),
-- so the client treated it as a melee dagger in the ranged slot. Throwing axes (333) and hammers (334) use stance 8
-- (thrown); model 638 "Norse Throwing Dagger" is the thrown-stance knife model.
UPDATE itemtemplate SET Model = 638 WHERE Object_Type = 16 AND Model = 1;

-- Thrown weapons are one-handed right-hand items (Hand 0) like the throwing axes that work; a few had Hand 1 (two-handed)
-- or Hand 2 (left hand).
UPDATE itemtemplate SET Hand = 0 WHERE Object_Type = 16 AND Hand <> 0;
