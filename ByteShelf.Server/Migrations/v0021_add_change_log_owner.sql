-- The owner of a row that goes with another (ChangeEntityType.Owned), such as the file of a reaction, on every entry
-- of it: a removal's payload is NULL, so the entry names the owner here, and what reads an entry alone (live
-- updates) finds the file from this one column, whatever the entry is. NULL on every other entry. Entries logged
-- before stay NULL: live updates read only entries logged after the server starts.
ALTER TABLE change_log ADD COLUMN owner_id TEXT;

-- In the change log's shape, so one query reads either. NULL: a replica applies a copy's states by the rows' own
-- repositories, which log them with their owners.
ALTER TABLE replication_copy ADD COLUMN owner_id TEXT;
