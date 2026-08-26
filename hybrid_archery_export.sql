-- =====================================================================================
-- Hybrid archery system: full export from dev DB (blackthorn @ 127.0.0.1), current state.
-- Includes the original 5 shot types (14 spell ranks) PLUS the new generic Shoot/Throw
-- spells for non-archer ranged classes (Crossbow/Shortbow/Thrown Weapons). Supersedes any
-- earlier export.
-- =====================================================================================
--
-- Two categories below, handle differently on prod:
--   PART 1 (INSERT) - brand new rows we created. Should not exist on prod yet.
--   PART 2 (UPDATE) - PRE-EXISTING rows we modified in place (redundant Archery spell
--            descriptions, and the real Longbows/Composite Bow/Recurve Bow specs'
--            Implementation column). These rows already exist on prod with their own
--            data - do NOT insert them, only apply the specific field changes below.
--
-- BEFORE RUNNING ON PRODUCTION:
--   1. Back up the DB (or at least these tables) first.
--   2. Check for collisions on prod (all should return zero rows before importing):
--        SELECT SpellID FROM Spell WHERE SpellID BETWEEN 1007901 AND 1007916;
--        SELECT TooltipId FROM Spell WHERE TooltipId IN (65311,65312,65313,65314,65315,65316,65317);
--        SELECT KeyName FROM SpellLine WHERE KeyName LIKE 'Hybrid%';
--        SELECT KeyName FROM Specialization WHERE KeyName LIKE 'HybridArchery%';
--      Dev and prod IDs are not guaranteed to line up (SpellID/TooltipId are manually
--      assigned, not auto-increment) - if any collide, renumber before import.
--   3. This SQL alone does nothing without the corresponding C# code deployed:
--        GameServer/spells/Archery/Hybrid/*.cs (all handlers + HybridArcherySpellLineSync.cs)
--        GameServer/Enums/eSpellType.cs (Hybrid* entries, including HybridShoot/HybridThrow)
--        GameServer/serverproperty/ServerProperties.cs (ENABLE_HYBRID_ARCHERY, default false)
--        GameServer/packets/Client/168/PlayerTrainRequestHandler.cs (RA-purchase sync hook)
--        GameServer/gameobjects/GamePlayer.cs (RefreshSpecDependantSkills sync hook)
--        GameServer/ECS-Components/CastingComponent.cs (archery/throw-scoped follow-up message)
--        GameServer/ECS-Components/PlayerCastingComponent.cs (archery/throw-scoped move-interrupt message)
--        GameServer/spells/SpellHandler.cs (GetSpellInterruptedMessage virtual hook)
--   4. ENABLE_HYBRID_ARCHERY defaults to false - the feature stays off on prod until that
--      server property is explicitly set to true.
--   5. Restart the server after import - SkillBase's spell/spec/tooltip caches, and the
--      Specialization.Implementation resolution, are only loaded once at boot.

-- =====================================================================================
-- PART 1: New rows (INSERT)
-- =====================================================================================

INSERT INTO `Spell` (`Spell_ID`, `SpellID`, `ClientEffect`, `Icon`, `Name`, `Description`, `Target`, `Range`, `Power`, `CastTime`, `Damage`, `DamageType`, `Type`, `Duration`, `Frequency`, `Pulse`, `PulsePower`, `Radius`, `RecastDelay`, `ResurrectHealth`, `ResurrectMana`, `Value`, `Concentration`, `LifeDrainReturn`, `AmnesiaChance`, `Message1`, `Message2`, `Message3`, `Message4`, `InstrumentRequirement`, `SpellGroup`, `EffectGroup`, `SubSpellID`, `MoveCast`, `Uninterruptible`, `IsPrimary`, `IsSecondary`, `AllowBolt`, `SharedTimerGroup`, `PackageID`, `IsFocus`, `TooltipId`, `LastTimeRowUpdated`) VALUES
    ('35c56940-55e3-46c8-9f5d-ce1913e8853d', 1007901, 0, 7400, 'Standard Shot', 'Draw and fire an arrow at your target. Draw times are dependent on your bow\'s speed and quickness stat.', 'Enemy', 2100, 0, 5, 0, 0, 'HybridStandardShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7400, '2000-01-01 00:00:00'),
    ('dfa4896c-e934-49dd-af07-8c4c8c711bb9', 1007902, 0, 7420, 'Critical Shot I', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7427, '2000-01-01 00:00:00'),
    ('b967d19a-1f72-41b3-85dd-ad5da23e7096', 1007903, 0, 7409, 'Long Shot', 'Focus your aim to fire an arrow at your target with increased range, penetrating bladeturns.', 'Enemy', 2500, 0, 7, 0, 0, 'HybridLongshot', 0, 0, 0, 0, 0, 300, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7436, '2000-01-01 00:00:00'),
    ('6effd639-d532-40fd-8956-4680047a139e', 1007904, 0, 7454, 'Volley', 'Draw and fire successive arrows at your ground-target, penetrating bladeturns.', 'Area', 2100, 0, 7, 0, 0, 'HybridVolley', 1, 0, 0, 0, 350, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7476, '2000-01-01 00:00:00'),
    ('8648539e-befd-4bdb-a2c3-89631ff5de26', 1007905, 0, 7428, 'Rapid Fire I', 'Draw and fire an arrow at your target with a faster draw time at the cost of reduced damage.', 'Enemy', 2100, 0, 3, 0, 0, 'HybridRapidFire', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007905, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7468, '2000-01-01 00:00:00'),
    ('26883e73-6469-4527-8bd2-a1640c1959c0', 1007906, 0, 7420, 'Critical Shot II', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7428, '2000-01-01 00:00:00'),
    ('699bf310-cafd-4741-9e14-8b2464853690', 1007907, 0, 7421, 'Critical Shot III', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7429, '2000-01-01 00:00:00'),
    ('a152c9db-a2c3-4816-bb96-cf66c99d6c24', 1007908, 0, 7421, 'Critical Shot IV', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7430, '2000-01-01 00:00:00'),
    ('86fb8023-2c24-4f67-8511-0021cdb33cc3', 1007909, 0, 7422, 'Critical Shot V', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7431, '2000-01-01 00:00:00'),
    ('6a51299a-3764-4772-81ab-348a4ed4e63f', 1007910, 0, 7422, 'Critical Shot VI', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7432, '2000-01-01 00:00:00'),
    ('81985e03-d205-4032-927c-4aaf4abe89bf', 1007911, 0, 7423, 'Critical Shot VII', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7433, '2000-01-01 00:00:00'),
    ('cf313646-5671-4287-a90f-08ab421b6afa', 1007912, 0, 7423, 'Critical Shot VIII', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7434, '2000-01-01 00:00:00'),
    ('251b20f5-15cf-41f5-b501-14569833e7fd', 1007913, 0, 7424, 'Critical Shot IX', 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.', 'Enemy', 2100, 0, 7, 0, 0, 'HybridCriticalShot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007902, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7435, '2000-01-01 00:00:00'),
    ('d9c56845-a26e-4450-aa99-ebf68778d49e', 1007914, 0, 7429, 'Rapid Fire II', 'Draw and fire an arrow at your target with a faster draw time at the cost of reduced damage.', 'Enemy', 2100, 0, 3, 0, 0, 'HybridRapidFire', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 1007905, 0, 0, 0, 0, 0, 0, 0, 0, '', 0, 7469, '2000-01-01 00:00:00'),
    ('972cb6a1-d236-4aff-8028-fd6ef33e02c7', 1007915, 7401, 7400, 'Shoot', 'Draw and fire an arrow at your target. Draw times are dependent on your bow\'s speed and quickness stat.', 'Enemy', 1500, 0, 5, 0, 0, 'HybridShoot', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, NULL, 0, 7401, '2000-01-01 00:00:00'),
    ('9179467d-1c12-401c-a192-4b86c8cfa85b', 1007916, 7293, 7293, 'Throw', 'Throw your weapon at your target.', 'Enemy', 1450, 0, 3, 0, 0, 'HybridThrow', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, '', '', '', '', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, NULL, 0, 7402, '2000-01-01 00:00:00');

INSERT INTO `SpellLine` (`KeyName`, `Name`, `Spec`, `IsBaseLine`, `PackageID`, `ClassIDHint`, `LastTimeRowUpdated`) VALUES
    ('HybridArchery_CompositeBow', 'Archery', 'Composite Bow', 0, NULL, 0, '2000-01-01 00:00:00'),
    ('HybridArchery_Longbows', 'Archery', 'Longbows', 0, NULL, 0, '2000-01-01 00:00:00'),
    ('HybridArchery_RecurveBow', 'Archery', 'Recurve Bow', 0, NULL, 0, '2000-01-01 00:00:00'),
    ('HybridCrossbowLine', 'Crossbow', 'HybridArchery_Crossbow', 1, NULL, 0, '2000-01-01 00:00:00'),
    ('HybridLongshotLine', 'Archery', 'HybridArchery_Longshot', 1, NULL, 0, '2000-01-01 00:00:00'),
    ('HybridShortbowLine', 'Shortbow', 'HybridArchery_Shortbow', 1, NULL, 0, '2000-01-01 00:00:00'),
    ('HybridThrowingWeaponLine', 'Throwing Weapon', 'HybridArchery_Throw', 1, NULL, 0, '2000-01-01 00:00:00'),
    ('HybridVolleyLine', 'Archery', 'HybridArchery_Volley', 1, NULL, 0, '2000-01-01 00:00:00');

INSERT INTO `LineXSpell` (`LineXSpell_ID`, `LineName`, `SpellID`, `Level`, `PackageID`, `LastTimeRowUpdated`) VALUES
    ('0e9aa61f-4921-469d-a541-d68ad9a13a18', 'HybridArchery_CompositeBow', 1007901, 1, NULL, '2000-01-01 00:00:00'),
    ('e99f4d14-59af-447c-89ef-5499b45a1821', 'HybridArchery_CompositeBow', 1007902, 3, NULL, '2000-01-01 00:00:00'),
    ('957e3eaf-560f-48f1-9a64-7be272d5648b', 'HybridArchery_CompositeBow', 1007906, 6, NULL, '2000-01-01 00:00:00'),
    ('70185bbc-2735-4054-989b-9534ee779546', 'HybridArchery_CompositeBow', 1007907, 9, NULL, '2000-01-01 00:00:00'),
    ('79bcdbad-ece4-471a-9f6c-49c82f83cd37', 'HybridArchery_CompositeBow', 1007908, 12, NULL, '2000-01-01 00:00:00'),
    ('998351d4-c81e-4c6a-9dcc-b5d36597cbee', 'HybridArchery_CompositeBow', 1007909, 15, NULL, '2000-01-01 00:00:00'),
    ('2f37af6b-19e9-4801-a339-6f20db21a683', 'HybridArchery_CompositeBow', 1007910, 18, NULL, '2000-01-01 00:00:00'),
    ('fba72e7b-4d0c-45e2-ad63-96fab9d93b44', 'HybridArchery_CompositeBow', 1007911, 21, NULL, '2000-01-01 00:00:00'),
    ('177251aa-34a9-46eb-a3f0-0850356d321b', 'HybridArchery_CompositeBow', 1007912, 24, NULL, '2000-01-01 00:00:00'),
    ('4f73eb00-420e-4b5e-bcda-1f4c1931fbbe', 'HybridArchery_CompositeBow', 1007913, 27, NULL, '2000-01-01 00:00:00'),
    ('b929b79c-fe5d-4529-8b55-b49bcc897def', 'HybridArchery_CompositeBow', 1007905, 35, NULL, '2000-01-01 00:00:00'),
    ('2739831d-388d-4e69-86c5-abb729c5ffd9', 'HybridArchery_CompositeBow', 1007914, 45, NULL, '2000-01-01 00:00:00'),
    ('251289fc-a1eb-4538-8867-c3d2e5cb9b74', 'HybridArchery_Longbows', 1007901, 1, NULL, '2000-01-01 00:00:00'),
    ('8cea30c1-123f-4d85-8534-d3bb14bd8e97', 'HybridArchery_Longbows', 1007902, 3, NULL, '2000-01-01 00:00:00'),
    ('de5d349d-c67b-436f-af53-0d7c45184538', 'HybridArchery_Longbows', 1007906, 6, NULL, '2000-01-01 00:00:00'),
    ('1fdee318-187e-4a0c-8580-74ad07654ec3', 'HybridArchery_Longbows', 1007907, 9, NULL, '2000-01-01 00:00:00'),
    ('bea35851-d4ff-4e2d-b922-214afdc8fc59', 'HybridArchery_Longbows', 1007908, 12, NULL, '2000-01-01 00:00:00'),
    ('d1ec2e5e-5da2-4952-a6ca-096076c75544', 'HybridArchery_Longbows', 1007909, 15, NULL, '2000-01-01 00:00:00'),
    ('4742abe7-74aa-4eb1-bdda-65bb1b797d72', 'HybridArchery_Longbows', 1007910, 18, NULL, '2000-01-01 00:00:00'),
    ('1fda0172-64ac-433e-a7c7-d4ba63aa0d41', 'HybridArchery_Longbows', 1007911, 21, NULL, '2000-01-01 00:00:00'),
    ('c8b00214-4619-4109-987a-718b9d213786', 'HybridArchery_Longbows', 1007912, 24, NULL, '2000-01-01 00:00:00'),
    ('ca1a1fd9-094b-4f03-9778-aa13f58c1bf6', 'HybridArchery_Longbows', 1007913, 27, NULL, '2000-01-01 00:00:00'),
    ('1c31055e-1742-492c-a2f4-8247b7bdead1', 'HybridArchery_Longbows', 1007905, 35, NULL, '2000-01-01 00:00:00'),
    ('9efd76c1-220c-43c5-bbb7-d3535e5415df', 'HybridArchery_Longbows', 1007914, 45, NULL, '2000-01-01 00:00:00'),
    ('a47302cc-1b0e-4ead-a121-8a81c4346b1e', 'HybridArchery_RecurveBow', 1007901, 1, NULL, '2000-01-01 00:00:00'),
    ('8d6044d3-26de-4c52-b97f-2a39d3890c1e', 'HybridArchery_RecurveBow', 1007902, 3, NULL, '2000-01-01 00:00:00'),
    ('c74914c4-6673-47af-9936-95fc4fb9a329', 'HybridArchery_RecurveBow', 1007906, 6, NULL, '2000-01-01 00:00:00'),
    ('3dc7f162-426e-4b60-a8a2-3041f13ef54e', 'HybridArchery_RecurveBow', 1007907, 9, NULL, '2000-01-01 00:00:00'),
    ('9235dade-595e-4459-b2c8-4d657ab7427a', 'HybridArchery_RecurveBow', 1007908, 12, NULL, '2000-01-01 00:00:00'),
    ('14d7ee74-4a86-4de4-abe3-d58d498a4dbd', 'HybridArchery_RecurveBow', 1007909, 15, NULL, '2000-01-01 00:00:00'),
    ('361742e7-2268-4af2-8ff1-f1d51c593588', 'HybridArchery_RecurveBow', 1007910, 18, NULL, '2000-01-01 00:00:00'),
    ('72401ad7-db09-44c6-8e04-3236b17ac9c5', 'HybridArchery_RecurveBow', 1007911, 21, NULL, '2000-01-01 00:00:00'),
    ('673f0a2c-8862-4903-aed0-ae2ca7120451', 'HybridArchery_RecurveBow', 1007912, 24, NULL, '2000-01-01 00:00:00'),
    ('9487ad8a-e597-465c-ae66-0d76a4392e20', 'HybridArchery_RecurveBow', 1007913, 27, NULL, '2000-01-01 00:00:00'),
    ('c6422409-067c-47b4-91eb-7f39ca2c3f13', 'HybridArchery_RecurveBow', 1007905, 35, NULL, '2000-01-01 00:00:00'),
    ('2137acb2-d932-4ffb-89ae-247cc9854463', 'HybridArchery_RecurveBow', 1007914, 45, NULL, '2000-01-01 00:00:00'),
    ('e793998d-f966-47e4-8b68-27c9363075df', 'HybridCrossbowLine', 1007915, 1, NULL, '2000-01-01 00:00:00'),
    ('a7505074-9860-4448-b826-f7904c1837d0', 'HybridLongshotLine', 1007903, 1, NULL, '2000-01-01 00:00:00'),
    ('47c78f34-2fdb-4989-85cc-307b014eb561', 'HybridShortbowLine', 1007915, 1, NULL, '2000-01-01 00:00:00'),
    ('a25eb28e-1fa2-45d6-90d2-499b31a709df', 'HybridThrowingWeaponLine', 1007916, 1, NULL, '2000-01-01 00:00:00'),
    ('7fa508d1-f1cc-46e8-955a-76984698031c', 'HybridVolleyLine', 1007904, 1, NULL, '2000-01-01 00:00:00');

INSERT INTO `Specialization` (`Specialization_ID`, `KeyName`, `Name`, `Icon`, `Description`, `Implementation`, `LastTimeRowUpdated`) VALUES
    ('3fe606de-8820-4354-a4c3-260ce713c5ef', 'HybridArchery_Crossbow', 'Abilities', 0, '', NULL, '2000-01-01 00:00:00'),
    ('6abe0408-745b-4dbe-98cb-f42f97c5848c', 'HybridArchery_Longshot', 'Abilities', 0, '', NULL, '2000-01-01 00:00:00'),
    ('179eff0d-9123-4641-8957-7c11e7df3ccd', 'HybridArchery_Shortbow', 'Abilities', 0, '', NULL, '2000-01-01 00:00:00'),
    ('386036f2-33a7-4f43-b45f-cd683e717cb1', 'HybridArchery_Throw', 'Abilities', 0, '', NULL, '2000-01-01 00:00:00'),
    ('7e934e44-26e8-487e-afc9-ef7f58c22fc5', 'HybridArchery_Volley', 'Abilities', 0, '', NULL, '2000-01-01 00:00:00');

-- =====================================================================================
-- PART 2: Pre-existing rows modified in place (UPDATE)
-- =====================================================================================

-- Redundant Archery spell rows: Description updated to mirror the matching hybrid spell's text
-- (the TooltipId collision mechanism means these rows' Description is what actually renders
-- in the client tooltip for the corresponding hybrid spell - see the architecture memory notes).
-- Note: Shoot/Throw use fresh, non-colliding TooltipIds (65316/65317) since no redundant
-- Archery-type counterpart exists for crossbow/thrown spells, so no UPDATE is needed for them.
UPDATE Spell SET `Description` = 'Draw and fire an arrow at your target. Draw times are dependent on your bow\'s speed and quickness stat.' WHERE `SpellID` = 7400; -- Standard Shot 1
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7427; -- Critical Shot 1
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7428; -- Critical Shot 2
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7429; -- Critical Shot 3
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7430; -- Critical Shot 4
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7431; -- Critical Shot 5
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7432; -- Critical Shot 6
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7433; -- Critical Shot 7
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7434; -- Critical Shot 8
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased damage, and bypassing bladeturns, at the cost of a longer draw time. Each rank further reduces draw time.' WHERE `SpellID` = 7435; -- Critical Shot 9
UPDATE Spell SET `Description` = 'Focus your aim to fire an arrow at your target with increased range, penetrating bladeturns.' WHERE `SpellID` = 7436; -- Long Shot 1
UPDATE Spell SET `Description` = 'Draw and fire an arrow at your target with a faster draw time at the cost of reduced damage.' WHERE `SpellID` = 7468; -- Rapid Shot 1
UPDATE Spell SET `Description` = 'Draw and fire an arrow at your target with a faster draw time at the cost of reduced damage.' WHERE `SpellID` = 7469; -- Rapid Shot 2
UPDATE Spell SET `Description` = 'Draw and fire successive arrows at your ground-target, penetrating bladeturns.' WHERE `SpellID` = 7476; -- Volley Shot 1
UPDATE Spell SET `Description` = 'Fire an arrow at your target.' WHERE `Spell_ID`='7401'; -- Standard Shot 2
UPDATE Spell SET `Description` = 'Throw a weapon at your target.' WHERE `Spell_ID`='7402'; -- Standard Shot 3

    
-- Real bow specs: Implementation set so multi-rank hybrid spells (Critical Shot/Rapid Fire) collapse
-- to show only the highest unlocked rank in the spellbook. Verified safe: no other SpellLine
-- references these specs; styles/abilities on them are unaffected (separate code path).
-- Shoot/Throw don't need this - they're single, unranked spells with no collapsing to do.
UPDATE Specialization SET `Implementation` = 'DOL.GS.LiveSpellHybridSpecialization' WHERE `KeyName` = 'Composite Bow';
UPDATE Specialization SET `Implementation` = 'DOL.GS.LiveSpellHybridSpecialization' WHERE `KeyName` = 'Longbows';
UPDATE Specialization SET `Implementation` = 'DOL.GS.LiveSpellHybridSpecialization' WHERE `KeyName` = 'Recurve Bow';

