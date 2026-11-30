-- Download links become share links (`/s/{code}`): a link shares a file or a folder, and opens as a page in
-- the web UI or as the file itself. Every link's URL carries a random code, of which the row keeps only the
-- SHA-256 (code_hash), so reading the database never hands out a working link; upload links are named so too.
--
-- The links made before carried a signed token the server no longer reads, so none is kept: a download link
-- lasted at most 7 days and an upload link at most 24 hours. SQLite cannot change a CHECK, so the table is
-- made anew. As before, every reference cascades, since nothing logs a link's removal.
DROP TABLE shelf_link;

CREATE TABLE shelf_link (
    id TEXT PRIMARY KEY,
    shelf_id TEXT NOT NULL REFERENCES shelf(id) ON DELETE CASCADE,
    kind TEXT NOT NULL CHECK (kind IN ('share', 'upload')),
    code_hash BLOB NOT NULL CHECK (length(code_hash) = 32),
    -- What a file's share link opens as; a folder's opens as a page alone, so has none.
    opens TEXT,
    -- A share link's file, or its folder.
    file_id TEXT REFERENCES file(id) ON DELETE CASCADE,
    directory_id TEXT REFERENCES directory(id) ON DELETE CASCADE,
    -- An upload link's place, whether it replaces a file there, and the description it stores.
    path TEXT,
    overwrite INTEGER,
    description TEXT,
    created_by_user_id TEXT REFERENCES user_account(id) ON DELETE CASCADE,
    created_by_key_id TEXT REFERENCES shelf_key(id) ON DELETE CASCADE,
    created_at TEXT NOT NULL,
    expires_at TEXT NOT NULL,
    CONSTRAINT shelf_link_one_maker CHECK ((created_by_user_id IS NULL) <> (created_by_key_id IS NULL)),
    -- IN is NULL for a NULL, which a CHECK lets through, so each column IN names is first said to be NOT NULL.
    CONSTRAINT shelf_link_kind_target CHECK (
        (kind = 'share' AND path IS NULL AND overwrite IS NULL AND description IS NULL
            AND ((file_id IS NOT NULL AND directory_id IS NULL AND opens IS NOT NULL AND opens IN ('page', 'file'))
                OR (file_id IS NULL AND directory_id IS NOT NULL AND opens IS NULL)))
        OR (kind = 'upload' AND opens IS NULL AND file_id IS NULL AND directory_id IS NULL
            AND path IS NOT NULL AND overwrite IS NOT NULL AND overwrite IN (0, 1)))
);

CREATE UNIQUE INDEX idx_shelf_link_code_hash ON shelf_link (code_hash);
CREATE INDEX idx_shelf_link_shelf ON shelf_link (shelf_id, created_at);
CREATE INDEX idx_shelf_link_expires_at ON shelf_link (expires_at);

-- For the cascades, which look a removed row's links up by these.
CREATE INDEX idx_shelf_link_file ON shelf_link (file_id) WHERE file_id IS NOT NULL;
CREATE INDEX idx_shelf_link_directory ON shelf_link (directory_id) WHERE directory_id IS NOT NULL;
CREATE INDEX idx_shelf_link_user ON shelf_link (created_by_user_id) WHERE created_by_user_id IS NOT NULL;
CREATE INDEX idx_shelf_link_key ON shelf_link (created_by_key_id) WHERE created_by_key_id IS NOT NULL;
