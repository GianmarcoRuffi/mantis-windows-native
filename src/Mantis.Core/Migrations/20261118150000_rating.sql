ALTER TABLE Tournament ADD COLUMN ratingTier TEXT;
ALTER TABLE Tournament ADD COLUMN ratingRevision INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Tournament ADD COLUMN ratingPending TEXT;
ALTER TABLE Tournament ADD COLUMN ratingReceipt TEXT;
CREATE TRIGGER protect_rating_event BEFORE DELETE ON Tournament WHEN OLD.ratingRevision > 0 OR OLD.ratingPending IS NOT NULL BEGIN SELECT RAISE(ABORT,'Torneo pubblicato'); END;
