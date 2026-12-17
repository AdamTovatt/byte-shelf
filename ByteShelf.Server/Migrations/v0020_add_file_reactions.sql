-- How people judged files (ByteShelfCommon.FileReaction, by its JSON name): a user or a key gives each kind at most
-- once a file. The change log names the row by a Guid made from the file, the reactor and the kind (FileReactionRecord.IdFor), so
-- a primary and its replicas never hold two rows for the same reaction.
-- A reaction goes with its file's row, and nothing logs that (ChangeEntityType.Owned): a replica keeps the reactions of
-- a file purged on its primary for as long as it keeps the file in its own trash. Deleting a user or a key logs the
-- removal of its reactions first; the cascades below only keep the database whole.
CREATE TABLE file_reaction (
    id TEXT PRIMARY KEY,
    file_id TEXT NOT NULL REFERENCES file(id) ON DELETE CASCADE,
    user_id TEXT REFERENCES user_account(id) ON DELETE CASCADE,
    shelf_key_id TEXT REFERENCES shelf_key(id) ON DELETE CASCADE,
    reaction TEXT NOT NULL CHECK (reaction IN ('love', 'good', 'bad', 'funny', 'toLookAt', 'done')),
    created_at TEXT NOT NULL,
    CONSTRAINT file_reaction_one_reactor CHECK ((user_id IS NULL) <> (shelf_key_id IS NULL))
);

-- The two unique indexes allow each reactor, user or key, one reaction of each kind to a file. The third serves the
-- cascade from a file and search by kind, which look up a file's reactions by its id and the kind.
CREATE UNIQUE INDEX idx_file_reaction_user ON file_reaction (file_id, reaction, user_id) WHERE user_id IS NOT NULL;
CREATE UNIQUE INDEX idx_file_reaction_key ON file_reaction (file_id, reaction, shelf_key_id) WHERE shelf_key_id IS NOT NULL;
CREATE INDEX idx_file_reaction_file ON file_reaction (file_id, reaction);

-- For the cascades from a user or a key, and for removing a reactor's reactions before it.
CREATE INDEX idx_file_reaction_by_user ON file_reaction (user_id) WHERE user_id IS NOT NULL;
CREATE INDEX idx_file_reaction_by_key ON file_reaction (shelf_key_id) WHERE shelf_key_id IS NOT NULL;
