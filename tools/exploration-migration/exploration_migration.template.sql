-- Blackthorn player_explored normalized-storage migration
-- Target verified against production MariaDB 12.2.2.
-- Generated batch size: {{BATCH_SIZE}} rows per transaction.
--
-- Requirements:
--   1. Deploy the accompanying GameServer code before running this file.
--   2. Run with an account allowed to CREATE/ALTER tables, triggers and procedures.
--   3. Take a current backup and ensure sufficient temporary disk capacity.
--   4. Run the complete file in one session (mariadb --database DB_NAME < this_file.sql).
--
-- Safety:
--   * The legacy player_explored table is never deleted or rewritten.
--   * A trigger mirrors new legacy writes while the historical rows are copied.
--   * Every batch commits independently and the checkpoint makes reruns resumable.
--   * Rollout properties change only after full membership validation succeeds.

SET NAMES utf8mb4;
SET SESSION sql_safe_updates = 0;
SET SESSION max_statement_time = 0;

CREATE TABLE IF NOT EXISTS exploration_entity (
    entity_id INT UNSIGNED NOT NULL AUTO_INCREMENT,
    entity_key VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    PRIMARY KEY (entity_id),
    UNIQUE KEY uq_exploration_entity_key (entity_key)
) ENGINE=InnoDB ROW_FORMAT=DYNAMIC;

CREATE TABLE IF NOT EXISTS character_explored (
    character_id BINARY(16) NOT NULL,
    entity_id INT UNSIGNED NOT NULL,
    explored_at DATETIME NOT NULL,
    source_type TINYINT UNSIGNED NULL,
    PRIMARY KEY (character_id, entity_id)
) ENGINE=InnoDB ROW_FORMAT=DYNAMIC;

CREATE TABLE IF NOT EXISTS account_explored (
    account_name VARCHAR(255) CHARACTER SET utf8mb3 COLLATE utf8mb3_general_ci NOT NULL,
    entity_id INT UNSIGNED NOT NULL,
    explored_at DATETIME NOT NULL,
    source_type TINYINT UNSIGNED NULL,
    PRIMARY KEY (account_name, entity_id)
) ENGINE=InnoDB ROW_FORMAT=DYNAMIC;

CREATE TABLE IF NOT EXISTS exploration_migration_state (
    migration_name VARCHAR(64) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    upper_legacy_id VARCHAR(255) CHARACTER SET utf32 COLLATE utf32_general_ci NOT NULL,
    last_legacy_id VARCHAR(255) CHARACTER SET utf32 COLLATE utf32_general_ci NULL,
    rows_scanned BIGINT UNSIGNED NOT NULL DEFAULT 0,
    completed_at DATETIME NULL,
    updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    PRIMARY KEY (migration_name)
) ENGINE=InnoDB ROW_FORMAT=DYNAMIC;

-- Ensure the rollout switches exist. The finalizer changes normalized reads only
-- after validation. Current processes should be restarted after this file ends.
INSERT INTO serverproperty
    (Category, `Key`, Description, DefaultValue, Value, LastTimeRowUpdated, ServerProperty_ID)
VALUES
    ('exploration', 'exploration_legacy_write_enabled',
     'Write discoveries to the legacy player_explored table. Keep enabled through the rollback window.',
     'True', 'True', UTC_TIMESTAMP(), UUID()),
    ('exploration', 'exploration_normalized_write_enabled',
     'Write discoveries to the normalized exploration tables.',
     'False', 'False', UTC_TIMESTAMP(), UUID()),
    ('exploration', 'exploration_normalized_read_enabled',
     'Read discoveries from normalized exploration tables after validation.',
     'False', 'False', UTC_TIMESTAMP(), UUID())
ON DUPLICATE KEY UPDATE
    Description = VALUES(Description),
    DefaultValue = VALUES(DefaultValue),
    LastTimeRowUpdated = UTC_TIMESTAMP();

DELIMITER $$

CREATE OR REPLACE TRIGGER trg_player_explored_normalize
AFTER INSERT ON player_explored
FOR EACH ROW
BEGIN
    DECLARE v_entity_id INT UNSIGNED DEFAULT 0;
    DECLARE v_source_type TINYINT UNSIGNED DEFAULT 255;
    DECLARE v_explored_at DATETIME;

    SET v_source_type = CASE NEW.Type
        WHEN 'area' THEN 1
        WHEN 'teleport' THEN 2
        WHEN 'zonetome' THEN 3
        WHEN 'mobexamine' THEN 4
        WHEN 'namedkill' THEN 5
        WHEN 'capital_visit' THEN 6
        WHEN 'first_free_teleport' THEN 7
        WHEN 'dungeonzone' THEN 8
        WHEN 'npcnear' THEN 9
        WHEN 'namedzonetome' THEN 10
        ELSE 255
    END;
    SET v_explored_at = CASE
        WHEN NEW.Date < '1000-01-01 00:00:00' THEN '1970-01-01 00:00:00'
        ELSE NEW.Date
    END;

    INSERT IGNORE INTO exploration_entity (entity_key)
    VALUES (CONVERT(NEW.EntityID USING utf8mb4) COLLATE utf8mb4_bin);

    SELECT entity_id INTO v_entity_id
    FROM exploration_entity
    WHERE entity_key = CONVERT(NEW.EntityID USING utf8mb4) COLLATE utf8mb4_bin
    LIMIT 1;

    IF NEW.AccountName IS NOT NULL THEN
        INSERT IGNORE INTO account_explored
            (account_name, entity_id, explored_at, source_type)
        VALUES
            (CONVERT(NEW.AccountName USING utf8mb3), v_entity_id, v_explored_at, v_source_type);
    ELSEIF NEW.PlayerID REGEXP
        '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$' THEN
        INSERT IGNORE INTO character_explored
            (character_id, entity_id, explored_at, source_type)
        VALUES
            (UNHEX(REPLACE(CONVERT(NEW.PlayerID USING ascii), '-', '')), v_entity_id, v_explored_at, v_source_type);
    END IF;
END$$

DROP PROCEDURE IF EXISTS migrate_player_explored_normalized$$
CREATE PROCEDURE migrate_player_explored_normalized()
main: BEGIN
    DECLARE v_migration_name VARCHAR(64) DEFAULT 'normalize_player_explored_v1';
    DECLARE v_upper VARCHAR(255) CHARACTER SET utf32 DEFAULT NULL;
    DECLARE v_last VARCHAR(255) CHARACTER SET utf32 DEFAULT NULL;
    DECLARE v_end VARCHAR(255) CHARACTER SET utf32 DEFAULT NULL;
    DECLARE v_count BIGINT UNSIGNED DEFAULT 0;
    DECLARE v_total BIGINT UNSIGNED DEFAULT 0;
    DECLARE v_invalid BIGINT UNSIGNED DEFAULT 0;
    DECLARE v_completed DATETIME DEFAULT NULL;
    DECLARE EXIT HANDLER FOR SQLEXCEPTION
    BEGIN
        ROLLBACK;
        RESIGNAL;
    END;

    SELECT upper_legacy_id, last_legacy_id, rows_scanned, completed_at
      INTO v_upper, v_last, v_total, v_completed
    FROM exploration_migration_state
    WHERE migration_name = v_migration_name
    LIMIT 1;

    IF v_upper IS NULL THEN
        SELECT player_explored_ID INTO v_upper
        FROM player_explored
        ORDER BY player_explored_ID DESC
        LIMIT 1;

        IF v_upper IS NULL THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'player_explored is empty';
        END IF;

        INSERT INTO exploration_migration_state
            (migration_name, upper_legacy_id, last_legacy_id, rows_scanned)
        VALUES
            (v_migration_name, v_upper, NULL, 0)
        ON DUPLICATE KEY UPDATE migration_name = VALUES(migration_name);
    ELSEIF v_completed IS NOT NULL THEN
        -- A rerun after a completed pass is an idempotent full reconciliation.
        -- This repairs any legacy-only write caused by a transient failure.
        SELECT player_explored_ID INTO v_upper
        FROM player_explored
        ORDER BY player_explored_ID DESC
        LIMIT 1;
        SET v_last = NULL;
        SET v_total = 0;
        UPDATE exploration_migration_state
        SET upper_legacy_id = v_upper,
            last_legacy_id = NULL,
            rows_scanned = 0,
            completed_at = NULL
        WHERE migration_name = v_migration_name;
    END IF;

    migration_loop: LOOP
        SET v_end = NULL;
        SET v_count = 0;

        SELECT MAX(batch_rows.player_explored_ID), COUNT(*)
          INTO v_end, v_count
        FROM (
            SELECT p.player_explored_ID
            FROM player_explored p
            WHERE (v_last IS NULL OR p.player_explored_ID > v_last)
              AND p.player_explored_ID <= v_upper
            ORDER BY p.player_explored_ID
            LIMIT {{BATCH_SIZE}}
        ) AS batch_rows;

        IF v_end IS NULL OR v_count = 0 THEN
            UPDATE exploration_migration_state
            SET completed_at = UTC_TIMESTAMP()
            WHERE migration_name = v_migration_name;
            COMMIT;
            LEAVE migration_loop;
        END IF;

        SELECT COUNT(*) INTO v_invalid
        FROM player_explored p
        WHERE (v_last IS NULL OR p.player_explored_ID > v_last)
          AND p.player_explored_ID <= v_end
          AND (
              CHAR_LENGTH(p.PlayerID) <> 36
              OR p.PlayerID NOT REGEXP
                 '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
          );

        IF v_invalid > 0 THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'Migration stopped: invalid character UUID in current batch';
        END IF;

        START TRANSACTION;

        INSERT IGNORE INTO exploration_entity (entity_key)
        SELECT DISTINCT CONVERT(p.EntityID USING utf8mb4) COLLATE utf8mb4_bin
        FROM player_explored p
        WHERE (v_last IS NULL OR p.player_explored_ID > v_last)
          AND p.player_explored_ID <= v_end;

        INSERT IGNORE INTO character_explored
            (character_id, entity_id, explored_at, source_type)
        -- Entity rows were inserted in this transaction, so their table
        -- statistics may still look empty. Keep the ranged legacy batch as
        -- the driving table and do one unique entity-key lookup per row.
        SELECT STRAIGHT_JOIN
            UNHEX(REPLACE(CONVERT(p.PlayerID USING ascii), '-', '')),
            e.entity_id,
            MIN(CASE
                WHEN p.Date < '1000-01-01 00:00:00' THEN '1970-01-01 00:00:00'
                ELSE p.Date
            END),
            MIN(CASE p.Type
                WHEN 'area' THEN 1
                WHEN 'teleport' THEN 2
                WHEN 'zonetome' THEN 3
                WHEN 'mobexamine' THEN 4
                WHEN 'namedkill' THEN 5
                WHEN 'capital_visit' THEN 6
                WHEN 'first_free_teleport' THEN 7
                WHEN 'dungeonzone' THEN 8
                WHEN 'npcnear' THEN 9
                WHEN 'namedzonetome' THEN 10
                ELSE 255
            END)
        FROM player_explored p
        INNER JOIN exploration_entity e
            ON e.entity_key = CONVERT(p.EntityID USING utf8mb4) COLLATE utf8mb4_bin
        WHERE (v_last IS NULL OR p.player_explored_ID > v_last)
          AND p.player_explored_ID <= v_end
          AND p.AccountName IS NULL
        GROUP BY UNHEX(REPLACE(CONVERT(p.PlayerID USING ascii), '-', '')), e.entity_id;

        INSERT IGNORE INTO account_explored
            (account_name, entity_id, explored_at, source_type)
        SELECT STRAIGHT_JOIN
            CONVERT(p.AccountName USING utf8mb3),
            e.entity_id,
            MIN(CASE
                WHEN p.Date < '1000-01-01 00:00:00' THEN '1970-01-01 00:00:00'
                ELSE p.Date
            END),
            MIN(CASE p.Type
                WHEN 'area' THEN 1
                WHEN 'teleport' THEN 2
                WHEN 'zonetome' THEN 3
                WHEN 'mobexamine' THEN 4
                WHEN 'namedkill' THEN 5
                WHEN 'capital_visit' THEN 6
                WHEN 'first_free_teleport' THEN 7
                WHEN 'dungeonzone' THEN 8
                WHEN 'npcnear' THEN 9
                WHEN 'namedzonetome' THEN 10
                ELSE 255
            END)
        FROM player_explored p
        INNER JOIN exploration_entity e
            ON e.entity_key = CONVERT(p.EntityID USING utf8mb4) COLLATE utf8mb4_bin
        WHERE (v_last IS NULL OR p.player_explored_ID > v_last)
          AND p.player_explored_ID <= v_end
          AND p.AccountName IS NOT NULL
        GROUP BY CONVERT(p.AccountName USING utf8mb3), e.entity_id;

        SET v_total = v_total + v_count;
        UPDATE exploration_migration_state
        SET last_legacy_id = v_end,
            rows_scanned = v_total,
            completed_at = NULL
        WHERE migration_name = v_migration_name;

        COMMIT;
        SET v_last = v_end;
        DO SLEEP(0.05);
    END LOOP;

    SELECT
        v_total AS legacy_rows_scanned,
        (SELECT COUNT(*) FROM exploration_entity) AS normalized_entities,
        (SELECT COUNT(*) FROM character_explored) AS character_memberships,
        (SELECT COUNT(*) FROM account_explored) AS account_memberships;
END$$

DROP PROCEDURE IF EXISTS validate_and_enable_normalized_exploration$$
CREATE PROCEDURE validate_and_enable_normalized_exploration()
BEGIN
    DECLARE v_invalid_uuid BIGINT UNSIGNED DEFAULT 0;
    DECLARE v_missing_character BIGINT UNSIGNED DEFAULT 0;
    DECLARE v_missing_account BIGINT UNSIGNED DEFAULT 0;

    SELECT COUNT(*) INTO v_invalid_uuid
    FROM player_explored p
    WHERE CHAR_LENGTH(p.PlayerID) <> 36
       OR p.PlayerID NOT REGEXP
          '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$';

    -- Keep the legacy table first even when entity statistics have not yet
    -- caught up with rows created by the backfill.
    SELECT STRAIGHT_JOIN COUNT(*) INTO v_missing_character
    FROM player_explored p
    INNER JOIN exploration_entity e
        ON e.entity_key = CONVERT(p.EntityID USING utf8mb4) COLLATE utf8mb4_bin
    LEFT JOIN character_explored ce
        ON ce.character_id = UNHEX(REPLACE(CONVERT(p.PlayerID USING ascii), '-', ''))
       AND ce.entity_id = e.entity_id
    WHERE p.AccountName IS NULL
      AND ce.entity_id IS NULL;

    SELECT STRAIGHT_JOIN COUNT(*) INTO v_missing_account
    FROM player_explored p
    INNER JOIN exploration_entity e
        ON e.entity_key = CONVERT(p.EntityID USING utf8mb4) COLLATE utf8mb4_bin
    LEFT JOIN account_explored ae
        ON ae.account_name = CONVERT(p.AccountName USING utf8mb3)
       AND ae.entity_id = e.entity_id
    WHERE p.AccountName IS NOT NULL
      AND ae.entity_id IS NULL;

    SELECT
        v_invalid_uuid AS invalid_character_uuids,
        v_missing_character AS missing_character_memberships,
        v_missing_account AS missing_account_memberships;

    IF v_invalid_uuid > 0 OR v_missing_character > 0 OR v_missing_account > 0 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Validation failed; normalized rollout properties were not enabled';
    END IF;

    UPDATE serverproperty
    SET Value = 'True', LastTimeRowUpdated = UTC_TIMESTAMP()
    WHERE `Key` IN (
        'exploration_legacy_write_enabled',
        'exploration_normalized_write_enabled',
        'exploration_normalized_read_enabled'
    );

    SELECT
        'VALIDATION PASSED' AS result,
        'Restart every game-server process to activate normalized reads and dual writes.' AS next_action;
END$$

DELIMITER ;

CALL migrate_player_explored_normalized();
CALL validate_and_enable_normalized_exploration();

SELECT
    table_name,
    table_rows,
    ROUND((data_length + index_length) / 1024 / 1024, 2) AS total_mib
FROM information_schema.tables
WHERE table_schema = DATABASE()
  AND table_name IN (
      'player_explored',
      'exploration_entity',
      'character_explored',
      'account_explored'
  )
ORDER BY table_name;

-- Keep trg_player_explored_normalize through the rollback window. Once every
-- process has run successfully with:
--   exploration_legacy_write_enabled=False
--   exploration_normalized_write_enabled=True
--   exploration_normalized_read_enabled=True
-- it is safe to run:
--   DROP TRIGGER IF EXISTS trg_player_explored_normalize;
-- The legacy player_explored table is intentionally retained.
