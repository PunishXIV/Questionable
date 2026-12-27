-- What went wrong and the zone the trip went to, worked out from the error, so it also covers zips from before.
ALTER TABLE zips ADD COLUMN problem TEXT GENERATED ALWAYS AS (
    CASE WHEN kind = 'mtr' AND error IS NOT NULL THEN
        CASE
            WHEN instr(error, 'No landable position') OR instr(error, 'did not land') OR instr(error, 'interaction landing')
                OR instr(error, 'interaction descent') OR instr(error, 'remained airborne') OR instr(error, 'Land before') THEN 'landing'
            WHEN instr(error, 'route was found') THEN 'no route'
            WHEN instr(error, 'stopped following the path') OR instr(error, 'became idle before')
                OR instr(error, 'no movement progress') THEN 'stopped'
            WHEN instr(error, 'did not accept') OR instr(error, 'rejected the') THEN 'path refused'
            WHEN instr(error, 'No complete') THEN 'no path to exit'
            WHEN instr(error, 'missing or untargetable') THEN 'target missing'
            WHEN instr(error, 'eleport') THEN 'teleport'
            WHEN instr(error, 'confirmation prompt') OR instr(error, 'Warp ') THEN 'warp'
            ELSE COALESCE(error_group, error)
        END || ' | ' ||
        CASE
            WHEN substr(error, instr(error, ') (PathTo') - 4, 1) = '(' THEN substr(error, instr(error, ') (PathTo') - 3, 3)
            WHEN substr(error, instr(error, ') (PathTo') - 5, 1) = '(' THEN substr(error, instr(error, ') (PathTo') - 4, 4)
            ELSE COALESCE(territory, '')
        END
    END) VIRTUAL;
-- 0 = only the report was kept, because enough zips of the same problem already were.
ALTER TABLE zips ADD COLUMN stored INTEGER NOT NULL DEFAULT 1;

CREATE INDEX zips_by_problem ON zips (problem, stored);
