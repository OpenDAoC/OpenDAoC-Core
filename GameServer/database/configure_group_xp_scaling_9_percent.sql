-- Configure the Phoenix-style group XP replacement with a 9% reduction per
-- eligible grouped contributor. Run as part of the deployment that contains
-- GroupExperienceScaling; existing ServerProperty rows override code defaults.

START TRANSACTION;

UPDATE ServerProperty
SET DefaultValue = '1.0',
    Value = '1.0'
WHERE ServerProperty.Key = 'xp_rate';

UPDATE ServerProperty
SET DefaultValue = '0.05',
    Value = '0.05'
WHERE ServerProperty.Key = 'unique_class_xp_bonus';

UPDATE ServerProperty
SET DefaultValue = '0,0,0,0,0,0,0,0',
    Value = '0,0,0,0,0,0,0,0'
WHERE ServerProperty.Key = 'group_size_xp_bonus';

INSERT INTO ServerProperty (Category, `Key`, Description, DefaultValue, Value)
VALUES
    (
        'blackthorn',
        'group_xp_scaling',
        'Per-player mob XP factors for 1-8 eligible contributors. Defaults to a 9% reduction per grouped player.',
        '1.0,0.82,0.73,0.64,0.55,0.46,0.37,0.28',
        '1.0,0.82,0.73,0.64,0.55,0.46,0.37,0.28'
    ),
    (
        'blackthorn',
        'solo_xp_bonus',
        'Post-rate PvE XP bonus for solo players.',
        '0.20',
        '0.20'
    )
ON DUPLICATE KEY UPDATE
    Description = VALUES(Description),
    DefaultValue = VALUES(DefaultValue),
    Value = VALUES(Value);

COMMIT;
