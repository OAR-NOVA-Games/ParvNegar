-- ParvNegar schema 3 (Phase 3A): key generations, rotation and transfer journal, sealed audit segments and the
-- durable license revision floor (docs/phase-03a/PHASE-03A-DESIGN.md §18.3, §18.6-§18.8). Migrations 1-2 unchanged.
-- An installation migrated from schema 2 is generation 1 in the legacy layout: id 'legacy', number 1.

ALTER TABLE installation_info ADD COLUMN generation_id TEXT NOT NULL DEFAULT 'legacy';
ALTER TABLE installation_info ADD COLUMN generation_number INTEGER NOT NULL DEFAULT 1 CHECK (generation_number >= 1);
ALTER TABLE installation_info ADD COLUMN license_max_revision INTEGER NOT NULL DEFAULT 0 CHECK (license_max_revision >= 0);
ALTER TABLE installation_info ADD COLUMN license_payload_sha256 BLOB NULL CHECK (license_payload_sha256 IS NULL OR length(license_payload_sha256) = 32);
-- 0 not yet initialized (first schema-3 sign-in decides), 1 established (revision and payload identity known),
-- 2 payload identity unknown (only a higher revision repairs it).
ALTER TABLE installation_info ADD COLUMN license_floor_state INTEGER NOT NULL DEFAULT 0 CHECK (license_floor_state IN (0, 1, 2));

-- Authenticated rotation / ownership-transfer journal. The 'source' row lives in the generation being replaced,
-- the 'target' row in the new generation; each is protected by its own database key (page AEAD).
CREATE TABLE rotation_operation (
    op_id                     TEXT PRIMARY KEY NOT NULL,
    kind                      TEXT NOT NULL CHECK (kind IN ('rotation', 'transfer')),
    role                      TEXT NOT NULL CHECK (role IN ('source', 'target')),
    install_id                TEXT NOT NULL,
    source_generation_id      TEXT NOT NULL,
    source_generation_number  INTEGER NOT NULL CHECK (source_generation_number >= 1),
    target_generation_id      TEXT NOT NULL,
    target_generation_number  INTEGER NOT NULL CHECK (target_generation_number = source_generation_number + 1),
    initiator_id              TEXT NOT NULL,
    recipient_id              TEXT NULL,
    state                     TEXT NOT NULL CHECK (
                                  (role = 'source' AND state = 'preparing') OR
                                  (role = 'target' AND state IN ('prepared', 'confirmed', 'committed', 'retiring', 'complete'))),
    backup_offer              TEXT NULL CHECK (backup_offer IS NULL OR backup_offer IN ('pending', 'accepted', 'declined', 'failed')),
    sealed_head_seq           INTEGER NULL,
    sealed_head_mac           BLOB NULL CHECK (sealed_head_mac IS NULL OR length(sealed_head_mac) = 32),
    sealed_final_hash         BLOB NULL CHECK (sealed_final_hash IS NULL OR length(sealed_final_hash) = 32),
    created_utc               TEXT NOT NULL,
    updated_utc               TEXT NOT NULL,
    CHECK ((kind = 'transfer') = (recipient_id IS NOT NULL))
) STRICT;

-- Audit rows are tagged with the key generation that wrote them; sequence numbers stay global.
ALTER TABLE audit_event ADD COLUMN generation INTEGER NOT NULL DEFAULT 1 CHECK (generation >= 1);

-- Sealed historical audit segments (keyless SHA-256 commitments, PHASE-03A-DESIGN §18.7).
CREATE TABLE audit_segment (
    generation         INTEGER PRIMARY KEY NOT NULL CHECK (generation >= 1),
    generation_id      TEXT NOT NULL,
    op_id              TEXT NOT NULL,
    first_seq          INTEGER NOT NULL,
    last_seq           INTEGER NOT NULL CHECK (last_seq >= first_seq - 1),
    final_hash         BLOB NOT NULL CHECK (length(final_hash) = 32),
    sealed_head_mac    BLOB NOT NULL CHECK (length(sealed_head_mac) = 32),
    anchor_seq         INTEGER NOT NULL,
    anchor_hash        BLOB NOT NULL CHECK (length(anchor_hash) = 32)
) STRICT;

-- Authenticated catalog of retained segments and pruning anchors (single row; created at the first seal).
CREATE TABLE audit_catalog (
    id             INTEGER PRIMARY KEY NOT NULL CHECK (id = 1),
    base_hash      BLOB NOT NULL CHECK (length(base_hash) = 32),
    dropped_count  INTEGER NOT NULL CHECK (dropped_count >= 0),
    state_mac      BLOB NOT NULL CHECK (length(state_mac) = 32)
) STRICT;
