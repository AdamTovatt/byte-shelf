-- The owner of a removed row that goes with another (ChangeEntityType.Owned), such as the file of a reaction taken
-- back: its removal's payload is NULL, so the entry names the owner here, and what reads the entry alone (live
-- updates) finds the file without the row's earlier states, which compaction drops. NULL on every other entry.
ALTER TABLE change_log ADD COLUMN owner_id TEXT;

-- In the change log's shape, so one query reads either. A whole copy holds only states, so this stays NULL here.
ALTER TABLE replication_copy ADD COLUMN owner_id TEXT;
