-- What a shelf's file rows take, kept as a running total so the quota check reads one column instead of summing the
-- shelf. Schema/shelf_used_bytes.sql keeps it with triggers, made anew at every start after the migrations, and sets it
-- from the rows then, which is the backfill. No CHECK against going below 0: a total gone wrong must not stop writes
-- until maintenance corrects it.
ALTER TABLE shelf ADD COLUMN used_bytes INTEGER NOT NULL DEFAULT 0;
