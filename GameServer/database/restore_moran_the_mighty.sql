-- Restore Moran's scripted epic-boss behaviour.
-- Apply after the server containing DOL.GS.MoranTheMighty has been deployed, then reload Moran or restart the region.
UPDATE mob
SET ClassType = 'DOL.GS.MoranTheMighty'
WHERE Mob_ID = 'a8ab1804-8e5a-4a43-b73a-9a56c37d1716'
  AND Name = 'Moran the Mighty';
