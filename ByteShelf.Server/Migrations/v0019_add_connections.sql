-- Connections: an MCP client a user signed in through OAuth, acting as that user on the shelves they
-- picked, each no further than the permission they picked there. Like links, connections are this
-- server's own: nothing here is in the change log, so replication never carries them, and every
-- reference cascades, since nothing logs a removal. Ending a connection deletes its row, which takes its
-- shelves, codes, refresh tokens and links with it.
CREATE TABLE connection (
    id TEXT PRIMARY KEY,
    user_id TEXT NOT NULL REFERENCES user_account(id) ON DELETE CASCADE,
    -- The SHA-256 of the authorization request it was approved on, so two approvals of that request at
    -- once name one connection rather than making two. Once the library completes the request it refuses
    -- any later approval itself (oauth_authorization_request.completed_at).
    request_hash TEXT NOT NULL,
    -- The client as shown at approval: its id, and the name it gave (or else its id's host or its id).
    client_id TEXT NOT NULL,
    client_name TEXT NOT NULL,
    approved_at TEXT NOT NULL,
    -- The stamp of its user's password as the session that approved it was signed in with
    -- (CredentialStamp): a password change or reset ends it, as it ends the sessions that predate it.
    credential_stamp TEXT NOT NULL,
    -- When it last got tokens: when its newest refresh token was stored. Null until its first.
    last_used_at TEXT
);

CREATE UNIQUE INDEX idx_connection_request_hash ON connection (request_hash);
CREATE INDEX idx_connection_user ON connection (user_id, approved_at);

-- The shelves a connection may reach, each with the most it may do there; what it may do is the lesser
-- of that and its user's own access at the time.
CREATE TABLE connection_shelf (
    connection_id TEXT NOT NULL REFERENCES connection(id) ON DELETE CASCADE,
    shelf_id TEXT NOT NULL REFERENCES shelf(id) ON DELETE CASCADE,
    permission TEXT NOT NULL CHECK (permission IN ('read', 'add_only', 'read_write')),
    PRIMARY KEY (connection_id, shelf_id)
);

CREATE INDEX idx_connection_shelf_shelf ON connection_shelf (shelf_id);

-- The OAuth authorization server's rows (EasyReasy.Auth's IOAuthServerStore, OAuthServerStore). Request
-- ids, codes, refresh tokens and client secrets are kept only as their SHA-256. A client id names a
-- registered client here or a client ID metadata document's URL, which is never stored, so nothing
-- references oauth_client. A code and a refresh token name their connection, the grant they were
-- issued under, and go with it: whatever the library invalidates ends the connection, so no row is ever
-- kept invalidated.
CREATE TABLE oauth_client (
    client_id TEXT PRIMARY KEY,
    client_secret_hash TEXT,
    authentication_method TEXT NOT NULL CHECK (authentication_method IN ('none', 'client_secret_basic', 'client_secret_post')),
    -- A JSON array of the redirect URIs.
    redirect_uris TEXT NOT NULL,
    client_name TEXT,
    client_uri TEXT,
    created_at TEXT NOT NULL
);

CREATE TABLE oauth_authorization_request (
    request_hash TEXT PRIMARY KEY,
    client_id TEXT NOT NULL,
    client_name TEXT,
    client_uri TEXT,
    redirect_uri TEXT NOT NULL,
    state TEXT,
    code_challenge TEXT NOT NULL,
    scope TEXT,
    resource TEXT,
    expires_at TEXT NOT NULL,
    completed_at TEXT
);

CREATE INDEX idx_oauth_authorization_request_client ON oauth_authorization_request (client_id);
CREATE INDEX idx_oauth_authorization_request_expires_at ON oauth_authorization_request (expires_at);

CREATE TABLE oauth_authorization_code (
    code_hash TEXT PRIMARY KEY,
    client_id TEXT NOT NULL,
    redirect_uri TEXT NOT NULL,
    code_challenge TEXT NOT NULL,
    resource TEXT,
    connection_id TEXT NOT NULL REFERENCES connection(id) ON DELETE CASCADE,
    subject TEXT NOT NULL,
    auth_type TEXT NOT NULL,
    serialized_claims TEXT,
    serialized_roles TEXT,
    family_id TEXT NOT NULL,
    expires_at TEXT NOT NULL,
    redeemed_at TEXT
);

CREATE INDEX idx_oauth_authorization_code_connection ON oauth_authorization_code (connection_id);
CREATE INDEX idx_oauth_authorization_code_client ON oauth_authorization_code (client_id);
CREATE INDEX idx_oauth_authorization_code_expires_at ON oauth_authorization_code (expires_at);

CREATE TABLE oauth_refresh_token (
    token_hash TEXT PRIMARY KEY,
    family_id TEXT NOT NULL,
    connection_id TEXT NOT NULL REFERENCES connection(id) ON DELETE CASCADE,
    client_id TEXT NOT NULL,
    subject TEXT NOT NULL,
    auth_type TEXT NOT NULL,
    serialized_claims TEXT,
    serialized_roles TEXT,
    created_at TEXT NOT NULL,
    expires_at TEXT NOT NULL,
    consumed_at TEXT
);

CREATE INDEX idx_oauth_refresh_token_family ON oauth_refresh_token (family_id);
CREATE INDEX idx_oauth_refresh_token_connection ON oauth_refresh_token (connection_id);
CREATE INDEX idx_oauth_refresh_token_client ON oauth_refresh_token (client_id);
CREATE INDEX idx_oauth_refresh_token_expires_at ON oauth_refresh_token (expires_at);

-- A link may be made by a connection too, and stops working with it. SQLite cannot change a CHECK, so the
-- table is made anew with the rows it holds.
CREATE TABLE shelf_link_new (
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
    created_by_connection_id TEXT REFERENCES connection(id) ON DELETE CASCADE,
    created_at TEXT NOT NULL,
    expires_at TEXT NOT NULL,
    CONSTRAINT shelf_link_one_maker CHECK (
        (created_by_user_id IS NOT NULL) + (created_by_key_id IS NOT NULL) + (created_by_connection_id IS NOT NULL) = 1),
    -- IN is NULL for a NULL, which a CHECK lets through, so each column IN names is first said to be NOT NULL.
    CONSTRAINT shelf_link_kind_target CHECK (
        (kind = 'share' AND path IS NULL AND overwrite IS NULL AND description IS NULL
            AND ((file_id IS NOT NULL AND directory_id IS NULL AND opens IS NOT NULL AND opens IN ('page', 'file'))
                OR (file_id IS NULL AND directory_id IS NOT NULL AND opens IS NULL)))
        OR (kind = 'upload' AND opens IS NULL AND file_id IS NULL AND directory_id IS NULL
            AND path IS NOT NULL AND overwrite IS NOT NULL AND overwrite IN (0, 1)))
);

INSERT INTO shelf_link_new (
    id, shelf_id, kind, code_hash, opens, file_id, directory_id, path, overwrite, description,
    created_by_user_id, created_by_key_id, created_by_connection_id, created_at, expires_at)
SELECT
    id, shelf_id, kind, code_hash, opens, file_id, directory_id, path, overwrite, description,
    created_by_user_id, created_by_key_id, NULL, created_at, expires_at
FROM shelf_link;

DROP TABLE shelf_link;
ALTER TABLE shelf_link_new RENAME TO shelf_link;

CREATE UNIQUE INDEX idx_shelf_link_code_hash ON shelf_link (code_hash);
CREATE INDEX idx_shelf_link_shelf ON shelf_link (shelf_id, created_at);
CREATE INDEX idx_shelf_link_expires_at ON shelf_link (expires_at);

-- For the cascades, which look a removed row's links up by these.
CREATE INDEX idx_shelf_link_file ON shelf_link (file_id) WHERE file_id IS NOT NULL;
CREATE INDEX idx_shelf_link_directory ON shelf_link (directory_id) WHERE directory_id IS NOT NULL;
CREATE INDEX idx_shelf_link_user ON shelf_link (created_by_user_id) WHERE created_by_user_id IS NOT NULL;
CREATE INDEX idx_shelf_link_key ON shelf_link (created_by_key_id) WHERE created_by_key_id IS NOT NULL;
CREATE INDEX idx_shelf_link_connection ON shelf_link (created_by_connection_id) WHERE created_by_connection_id IS NOT NULL;
