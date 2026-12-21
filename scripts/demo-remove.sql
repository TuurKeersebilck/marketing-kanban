-- Removes what demo-seed.sql added, by its fixed ids: the 3 demo boards with everything on them (also tickets you
-- added there yourself) and the 4 demo people. Your own boards stay. Everything or nothing: it stops when a demo
-- person is still used on one of your own boards.
--   docker compose exec -T db sh -c 'psql -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' < demo-remove.sql

BEGIN;
DELETE FROM "Tickets" WHERE "BoardId" IN ('de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000006');
DELETE FROM "RecurringTasks" WHERE "BoardId" IN ('de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000006');
DELETE FROM "Boards" WHERE "Id" IN ('de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000006');
DELETE FROM "UserNotificationPreferences" WHERE "UserId" IN ('de300000-0000-4000-8000-000000000003', 'de300000-0000-4000-8000-000000000001', 'de300000-0000-4000-8000-000000000002', 'de300000-0000-4000-8000-000000000004');
DELETE FROM "Users" WHERE "Id" IN ('de300000-0000-4000-8000-000000000003', 'de300000-0000-4000-8000-000000000001', 'de300000-0000-4000-8000-000000000002', 'de300000-0000-4000-8000-000000000004');
COMMIT;
\echo Demo data removed.
