-- Roll back only the ten additional climbing flags from eight-points.sql.
-- Keep the schema column while the accompanying server code is deployed.
START TRANSACTION;
UPDATE keepcomponent
SET AllowClimbing = 0
WHERE (KeepTemplateID = 1 AND KeepComponent_ID IN (
    '3cdd175d-078a-4c1f-9f7b-0c3418a8b062',
    'ff8b387e-17ba-46d4-8cc0-8f2d473209a5',
    '757520be-ae2a-4728-8a81-a926ed6a6a23',
    'f1e3fd63-9148-4475-9c22-85498c374b37',
    'f739e479-de49-474e-a8a9-1cd557169126'
)) OR (KeepTemplateID = 4 AND KeepComponent_ID IN (
    '4e6f9adf-6938-4802-9def-56c0c7efb7d1',
    '45a871c5-f1d2-4265-bd55-3de9d142d160',
    'd40f1c65-3e16-4af4-ae18-01386fc76e92',
    '47f2a355-4ba9-408b-82bd-a3de49a89346',
    '2df7e5e7-c4f9-4612-8d2d-83d2e3d66893'
));
SELECT KeepTemplateID, SUM(Skin = 9 OR AllowClimbing = 1) AS climbable_components
FROM keepcomponent
WHERE KeepTemplateID IN (1, 4) AND Skin < 20
GROUP BY KeepTemplateID;
-- Expect 3 for each template, then COMMIT; otherwise ROLLBACK.
