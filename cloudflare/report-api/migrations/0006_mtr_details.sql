-- MappingTheRealm's version, its own failure code and the zone the trip went to, from report.json. Older clients send none.
ALTER TABLE zips ADD COLUMN mtr_version TEXT;
ALTER TABLE zips ADD COLUMN failure_code TEXT;
ALTER TABLE zips ADD COLUMN target_territory INTEGER;

-- As in 0005, plus the errors it couldn't sort: those stayed apart per language, since the text names zones.
DROP INDEX zips_by_problem;
ALTER TABLE zips DROP COLUMN problem;
ALTER TABLE zips ADD COLUMN problem TEXT GENERATED ALWAYS AS (
    CASE WHEN kind = 'mtr' AND error IS NOT NULL THEN
        CASE
            WHEN instr(error, 'No landable position') OR instr(error, 'did not land') OR instr(error, 'interaction landing')
                OR instr(error, 'interaction descent') OR instr(error, 'remained airborne') OR instr(error, 'Land before')
                OR instr(error, 'verified landing') THEN 'landing'
            WHEN instr(error, 'route was found') THEN 'no route'
            WHEN instr(error, 'stopped following the path') OR instr(error, 'became idle before')
                OR instr(error, 'no movement progress') THEN 'stopped'
            WHEN instr(error, 'did not accept') OR instr(error, 'rejected the') THEN 'path refused'
            WHEN instr(error, 'No complete') THEN 'no path to exit'
            WHEN instr(error, 'missing or untargetable') THEN 'target missing'
            WHEN instr(error, 'eleport') THEN 'teleport'
            WHEN instr(error, 'confirmation prompt') OR instr(error, 'Warp ') THEN 'warp'
            WHEN instr(error, 'Could not reach ground') THEN 'no ground'
            WHEN instr(error, 'left the destination territory') OR instr(error, 'changed territory') THEN 'left the zone'
            WHEN instr(error, 'Aethernet menu') THEN 'aethernet'
            WHEN instr(error, 'zone loading is off') OR instr(error, 'zone cache') THEN 'no zone data'
            WHEN instr(error, 'live navigation data') OR instr(error, 'did not become ready') THEN 'zone not ready'
            ELSE COALESCE(NULLIF(failure_code, 'Failed'), error_group, error)
        END || ' | ' ||
        COALESCE(target_territory, CASE
            WHEN substr(error, instr(error, ') (PathTo') - 4, 1) = '(' THEN substr(error, instr(error, ') (PathTo') - 3, 3)
            WHEN substr(error, instr(error, ') (PathTo') - 5, 1) = '(' THEN substr(error, instr(error, ') (PathTo') - 4, 4)
            ELSE COALESCE(territory, '')
        END)
    END) VIRTUAL;

CREATE INDEX zips_by_problem ON zips (problem, stored);
