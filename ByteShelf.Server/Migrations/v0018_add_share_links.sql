-- Download links become share links (`/s/{code}`): a link shares a file or a folder, and opens as a page in
-- the web UI or as the file itself. Its URL carries a random code, of which the row keeps only the SHA-256
-- (code_hash), so reading the database never hands out a working link. Upload links keep their signed token,
-- which names the row by id.
--
-- The links made before carried a signed token the server no longer reads, so they are not kept: they lasted
-- at most 7 days. SQLite cannot change a CHECK, so the table is made anew with the upload links it held. As
-- before, every reference cascades, since nothing logs a link's removal.
CREATE TABLE shelf_link_new (
    id TEXT PRIMARY KEY,
    shelf_id TEXT NOT NULL REFERENCES shelf(id) ON DELETE CASCADE,
    kind TEXT NOT NULL CHECK (kind IN ('share', 'upload')),
    -- A share link's code, hashed, and what it opens as.
    code_hash BLOB,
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
    CONSTRAINT shelf_link_kind_target CHECK (
        (kind = 'share' AND length(code_hash) = 32 AND path IS NULL AND overwrite IS NULL AND description IS NULL
            AND ((file_id IS NOT NULL AND directory_id IS NULL AND opens IN ('page', 'file'))
                OR (file_id IS NULL AND directory_id IS NOT NULL AND opens = 'page')))
        OR (kind = 'upload' AND code_hash IS NULL AND opens IS NULL AND file_id IS NULL AND directory_id IS NULL
            AND path IS NOT NULL AND overwrite IN (0, 1)))
);

INSERT INTO shelf_link_new (id, shelf_id, kind, path, overwrite, description, created_by_user_id, created_by_key_id, created_at, expires_at)
SELECT id, shelf_id, kind, path, overwrite, description, created_by_user_id, created_by_key_id, created_at, expires_at
FROM shelf_link
WHERE kind = 'upload';

DROP TABLE shelf_link;

ALTER TABLE shelf_link_new RENAME TO shelf_link;

CREATE UNIQUE INDEX idx_shelf_link_code_hash ON shelf_link (code_hash) WHERE code_hash IS NOT NULL;
CREATE INDEX idx_shelf_link_shelf ON shelf_link (shelf_id, created_at);
CREATE INDEX idx_shelf_link_expires_at ON shelf_link (expires_at);

-- For the cascades, which look a removed row's links up by these.
CREATE INDEX idx_shelf_link_file ON shelf_link (file_id) WHERE file_id IS NOT NULL;
CREATE INDEX idx_shelf_link_directory ON shelf_link (directory_id) WHERE directory_id IS NOT NULL;
CREATE INDEX idx_shelf_link_user ON shelf_link (created_by_user_id) WHERE created_by_user_id IS NOT NULL;
CREATE INDEX idx_shelf_link_key ON shelf_link (created_by_key_id) WHERE created_by_key_id IS NOT NULL;
