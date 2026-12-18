-- Each shelf's used bytes (shelf.used_bytes, a column the migrations own): what its file rows take, kept as a running
-- total so the quota check reads one column instead of summing the shelf. The triggers below keep it, so no write path
-- can skip them; storage.maintenance compares it with the count and corrects a shelf that differs. A server's own, as
-- derived_size is: never in the shelf's change log entries, so a replica counts what it holds and made.
--
-- No migration: at every start, once the migrations are done, DatabaseMigrator drops every view and trigger and runs
-- this, in one transaction. So an edit here takes effect at the next start. It drops them before pending migrations
-- too, so a migration that rebuilds a table meets none that name it; no migration may make or use what this makes.

-- What each shelf's file rows take, counted from them: every row, live or in the trash, at its size_bytes, plus for each
-- row the size of every derived file of its contents, so identical contents count on every row that holds them.
CREATE VIEW shelf_used_bytes_recount AS
SELECT
    shelf.id AS shelf_id,
    (SELECT COALESCE(SUM(file.size_bytes), 0) FROM file WHERE file.shelf_id = shelf.id)
        + (SELECT COALESCE(SUM(derived_size.size_bytes), 0) FROM file JOIN derived_size ON derived_size.sha256 = file.sha256 WHERE file.shelf_id = shelf.id)
        AS recounted_bytes
FROM shelf;

-- A file row counts its own bytes and those of every derived file of its contents on its shelf.
CREATE TRIGGER file_used_bytes_insert AFTER INSERT ON file
BEGIN
    UPDATE shelf
    SET used_bytes = used_bytes + NEW.size_bytes + (SELECT COALESCE(SUM(size_bytes), 0) FROM derived_size WHERE sha256 = NEW.sha256)
    WHERE id = NEW.shelf_id;
END;

CREATE TRIGGER file_used_bytes_delete AFTER DELETE ON file
BEGIN
    UPDATE shelf
    SET used_bytes = used_bytes - OLD.size_bytes - (SELECT COALESCE(SUM(size_bytes), 0) FROM derived_size WHERE sha256 = OLD.sha256)
    WHERE id = OLD.shelf_id;
END;

-- A swap changes a row's size and contents; a row moving to another shelf counts there instead. An upsert's update
-- names every column, so the condition skips one that changes none of these.
CREATE TRIGGER file_used_bytes_update AFTER UPDATE OF size_bytes, sha256, shelf_id ON file
WHEN OLD.size_bytes IS NOT NEW.size_bytes OR OLD.sha256 IS NOT NEW.sha256 OR OLD.shelf_id IS NOT NEW.shelf_id
BEGIN
    UPDATE shelf
    SET used_bytes = used_bytes - OLD.size_bytes - (SELECT COALESCE(SUM(size_bytes), 0) FROM derived_size WHERE sha256 = OLD.sha256)
    WHERE id = OLD.shelf_id;

    UPDATE shelf
    SET used_bytes = used_bytes + NEW.size_bytes + (SELECT COALESCE(SUM(size_bytes), 0) FROM derived_size WHERE sha256 = NEW.sha256)
    WHERE id = NEW.shelf_id;
END;

-- A derived file counts once for every file row that holds its contents, on each shelf that has one (idx_file_sha256).
CREATE TRIGGER derived_size_used_bytes_insert AFTER INSERT ON derived_size
BEGIN
    UPDATE shelf
    SET used_bytes = used_bytes + NEW.size_bytes * (SELECT COUNT(*) FROM file WHERE file.sha256 = NEW.sha256 AND file.shelf_id = shelf.id)
    WHERE id IN (SELECT shelf_id FROM file WHERE sha256 = NEW.sha256);
END;

CREATE TRIGGER derived_size_used_bytes_delete AFTER DELETE ON derived_size
BEGIN
    UPDATE shelf
    SET used_bytes = used_bytes - OLD.size_bytes * (SELECT COUNT(*) FROM file WHERE file.sha256 = OLD.sha256 AND file.shelf_id = shelf.id)
    WHERE id IN (SELECT shelf_id FROM file WHERE sha256 = OLD.sha256);
END;

CREATE TRIGGER derived_size_used_bytes_update AFTER UPDATE OF sha256, size_bytes ON derived_size
WHEN OLD.size_bytes IS NOT NEW.size_bytes OR OLD.sha256 IS NOT NEW.sha256
BEGIN
    UPDATE shelf
    SET used_bytes = used_bytes - OLD.size_bytes * (SELECT COUNT(*) FROM file WHERE file.sha256 = OLD.sha256 AND file.shelf_id = shelf.id)
    WHERE id IN (SELECT shelf_id FROM file WHERE sha256 = OLD.sha256);

    UPDATE shelf
    SET used_bytes = used_bytes + NEW.size_bytes * (SELECT COUNT(*) FROM file WHERE file.sha256 = NEW.sha256 AND file.shelf_id = shelf.id)
    WHERE id IN (SELECT shelf_id FROM file WHERE sha256 = NEW.sha256);
END;

-- A replica's whole copy writes each entity's newest entry, with foreign keys deferred, so a shelf renamed or given a
-- new quota after its files were stored arrives after them, when the file triggers found no shelf to count on. A new
-- shelf therefore counts the rows already there; on a primary it holds none. An upsert of a shelf that is there runs
-- its update instead, which names no used_bytes and leaves it as it is.
CREATE TRIGGER shelf_used_bytes_insert AFTER INSERT ON shelf
BEGIN
    UPDATE shelf SET used_bytes = (SELECT recounted_bytes FROM shelf_used_bytes_recount WHERE shelf_used_bytes_recount.shelf_id = NEW.id)
    WHERE id = NEW.id;
END;

-- Nothing counted while the migrations ran, nor while whatever this file did not make yet was missing, so every shelf
-- starts from its count; from here the triggers keep it.
UPDATE shelf SET used_bytes = (SELECT recounted_bytes FROM shelf_used_bytes_recount WHERE shelf_used_bytes_recount.shelf_id = shelf.id);
