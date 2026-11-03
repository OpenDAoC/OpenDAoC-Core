-- Prepared from production on 2026-10-22. Not applied.
-- Requires the accompanying GameKeepComponent.AllowClimbing server change.
-- FIRST validate climbing on skins 1 and 2 in a development client.
-- Run interactively: the data transaction is deliberately left uncommitted.
-- DDL commits independently; keep this column when rolling back the data.
ALTER TABLE keepcomponent
    ADD COLUMN IF NOT EXISTS AllowClimbing TINYINT(1) NOT NULL DEFAULT 0;

START TRANSACTION;

-- Existing climbable walls remain unchanged. Add five inclined wall sections
-- per template, distributed around the perimeter. Preserve every model,
-- position, heading, component ID, guard position and hook point.
UPDATE keepcomponent
SET AllowClimbing = 1
WHERE
    (KeepTemplateID = 1 AND (
        (KeepComponent_ID = '3cdd175d-078a-4c1f-9f7b-0c3418a8b062' AND ID = 1  AND Skin = 2 AND X = -5 AND Y = -6 AND Heading = 0) OR
        (KeepComponent_ID = 'ff8b387e-17ba-46d4-8cc0-8f2d473209a5' AND ID = 2  AND Skin = 1 AND X =  4 AND Y = -6 AND Heading = 0) OR
        (KeepComponent_ID = '757520be-ae2a-4728-8a81-a926ed6a6a23' AND ID = 6  AND Skin = 1 AND X = -7 AND Y = -2 AND Heading = 1) OR
        (KeepComponent_ID = 'f1e3fd63-9148-4475-9c22-85498c374b37' AND ID = 11 AND Skin = 2 AND X = -7 AND Y =  7 AND Heading = 1) OR
        (KeepComponent_ID = 'f739e479-de49-474e-a8a9-1cd557169126' AND ID = 12 AND Skin = 1 AND X =  8 AND Y =  5 AND Heading = 3)
    )) OR
    (KeepTemplateID = 4 AND (
        (KeepComponent_ID = '4e6f9adf-6938-4802-9def-56c0c7efb7d1' AND ID = 1  AND Skin = 2 AND X =  5 AND Y = -7 AND Heading = 0) OR
        (KeepComponent_ID = '45a871c5-f1d2-4265-bd55-3de9d142d160' AND ID = 11 AND Skin = 1 AND X = -3 AND Y =  7 AND Heading = 2) OR
        (KeepComponent_ID = 'd40f1c65-3e16-4af4-ae18-01386fc76e92' AND ID = 13 AND Skin = 1 AND X =  3 AND Y =  9 AND Heading = 2) OR
        (KeepComponent_ID = '47f2a355-4ba9-408b-82bd-a3de49a89346' AND ID = 15 AND Skin = 1 AND X =  8 AND Y = -3 AND Heading = 3) OR
        (KeepComponent_ID = '2df7e5e7-c4f9-4612-8d2d-83d2e3d66893' AND ID = 17 AND Skin = 1 AND X =  6 AND Y =  3 AND Heading = 3)
    ));

-- Expect six rows, each with 8 climbable_components and 5 added_components.
SELECT k.KeepID, k.Name, k.KeepTemplateID,
       SUM(c.Skin = 9 OR c.AllowClimbing = 1) AS climbable_components,
       SUM(c.AllowClimbing = 1) AS added_components
FROM `keep` k
JOIN keepcomponent c ON c.KeepTemplateID = k.KeepTemplateID AND c.Skin < 20
WHERE k.Region IN (239, 240, 241) AND k.KeepTemplateID IN (1, 4)
GROUP BY k.KeepID, k.Name, k.KeepTemplateID
ORDER BY k.KeepTemplateID, k.Region;

-- If ALL SIX rows match the expected counts, execute COMMIT in this session.
-- Otherwise execute ROLLBACK. Do not close the session before deciding.
-- Deploy the accompanying server and restart/reload keeps after committing.
