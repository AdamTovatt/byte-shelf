-- Deleting a directory has SQLite check the foreign keys that point at it, by looking up file and directory rows by
-- the child column through the query planner. The only indexes on these columns were partial ones (the live names,
-- which leave trashed rows out, and the one root per shelf, which leaves out every directory but the roots), which
-- `col = ?` cannot use, so each check scanned the table: a purge batch of directories held the write lock for tens
-- of seconds. These sit beside them.
CREATE INDEX idx_file_directory_id ON file (directory_id);
CREATE INDEX idx_directory_parent_id ON directory (parent_id);
CREATE INDEX idx_directory_shelf_id ON directory (shelf_id);
