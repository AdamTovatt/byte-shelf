-- The owner of a row that goes with another (ChangeEntityType.Owned), such as the file of a reaction, on every entry
-- of it: a removal's payload is NULL, so the entry names the owner here, and what reads an entry alone (live
-- updates) finds the file from this one column, whatever the entry is. NULL on every other entry. Entries logged
-- before stay NULL: live updates read only entries logged after the server starts. A replica's replication_copy
-- has no such column: the replica applies a copy's states through the rows' own repositories, which log their
-- owners.
ALTER TABLE change_log ADD COLUMN owner_id TEXT;
