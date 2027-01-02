-- Demo data for a TEST installation: 4 people, 3 boards (SOC, WEB, EVT) and 20 tickets with due dates around today.
-- Everything or nothing: when a board with one of these prefixes exists already, it stops and changes nothing.
-- The demo people have no password, so nobody can sign in as them, and email to them is off.
-- Remove it again with demo-remove.sql. In the folder with docker-compose.yml:
--   docker compose exec -T db sh -c 'psql -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' < demo-seed.sql

BEGIN;

-- The boards are made by the oldest workspace admin.
CREATE TEMP TABLE demo_admin ON COMMIT DROP AS
  SELECT "Id" AS id FROM "Users" WHERE "WorkspaceRole" = 'Admin' AND NOT "IsDisabled" ORDER BY "CreatedAt" LIMIT 1;
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM demo_admin) THEN RAISE EXCEPTION 'No active workspace admin found. Nothing was changed.'; END IF;
  IF EXISTS (SELECT 1 FROM "Boards" WHERE "Prefix" IN ('SOC', 'WEB', 'EVT')) THEN RAISE EXCEPTION 'A board with prefix SOC, WEB or EVT already exists. Nothing was changed.'; END IF;
END $$;

INSERT INTO "Users" ("Id", "DisplayName", "WorkspaceRole", "IsDisabled", "CreatedAt", "UserName", "NormalizedUserName", "Email", "NormalizedEmail", "EmailConfirmed", "SecurityStamp", "ConcurrencyStamp", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount", "AvatarVersion", "HasAvatar") VALUES
  ('de300000-0000-4000-8000-000000000001', 'Lena Vos', 'Member', false, now() - interval '14 days 5399 milliseconds', 'lena@demo.invalid', 'LENA@DEMO.INVALID', 'lena@demo.invalid', 'LENA@DEMO.INVALID', true, '1be310642288401cbd12884cb2377939', 'e9bba713-2f2e-40e6-9818-87da061a08db', false, false, false, 0, 0, false),
  ('de300000-0000-4000-8000-000000000002', 'Milan Peeters', 'Member', false, now() - interval '14 days 4858 milliseconds', 'milan@demo.invalid', 'MILAN@DEMO.INVALID', 'milan@demo.invalid', 'MILAN@DEMO.INVALID', true, '03c73bb78cae46c9bb9e88085a38a2bd', '0222f0be-8d1b-4bc0-835d-a6d2aeabc0cd', false, false, false, 0, 0, false),
  ('de300000-0000-4000-8000-000000000003', 'Sara Claes', 'Member', false, now() - interval '14 days 4537 milliseconds', 'sara@demo.invalid', 'SARA@DEMO.INVALID', 'sara@demo.invalid', 'SARA@DEMO.INVALID', true, '3b8926c2861848cf94a94842e727f9d9', '6f69fa89-2e7a-484f-bef6-389b3b2bc1b9', false, false, false, 0, 0, false),
  ('de300000-0000-4000-8000-000000000004', 'Noor (Studio Kade)', 'Member', false, now() - interval '14 days 4216 milliseconds', 'noor@demo.invalid', 'NOOR@DEMO.INVALID', 'noor@demo.invalid', 'NOOR@DEMO.INVALID', true, '290559b6bda64a56ac56b841cddbdb8d', 'fea1ee5e-3aa6-41c8-8407-c3f3fcd0285a', false, false, false, 0, 0, false);

INSERT INTO "UserNotificationPreferences" ("UserId", "Event", "Enabled") VALUES
  ('de300000-0000-4000-8000-000000000003', 'Mentioned', false),
  ('de300000-0000-4000-8000-000000000003', 'RemindersForWatched', false),
  ('de300000-0000-4000-8000-000000000003', 'Overdue', false),
  ('de300000-0000-4000-8000-000000000003', 'DueToday', false),
  ('de300000-0000-4000-8000-000000000003', 'DueTomorrow', false),
  ('de300000-0000-4000-8000-000000000003', 'Commented', false),
  ('de300000-0000-4000-8000-000000000003', 'DueDateChanged', false),
  ('de300000-0000-4000-8000-000000000003', 'StatusChanged', false),
  ('de300000-0000-4000-8000-000000000003', 'Assigned', false),
  ('de300000-0000-4000-8000-000000000001', 'Assigned', false),
  ('de300000-0000-4000-8000-000000000001', 'StatusChanged', false),
  ('de300000-0000-4000-8000-000000000001', 'DueDateChanged', false),
  ('de300000-0000-4000-8000-000000000001', 'Commented', false),
  ('de300000-0000-4000-8000-000000000001', 'DueTomorrow', false),
  ('de300000-0000-4000-8000-000000000001', 'DueToday', false),
  ('de300000-0000-4000-8000-000000000001', 'Overdue', false),
  ('de300000-0000-4000-8000-000000000001', 'RemindersForWatched', false),
  ('de300000-0000-4000-8000-000000000001', 'Mentioned', false),
  ('de300000-0000-4000-8000-000000000002', 'Mentioned', false),
  ('de300000-0000-4000-8000-000000000002', 'RemindersForWatched', false),
  ('de300000-0000-4000-8000-000000000002', 'Overdue', false),
  ('de300000-0000-4000-8000-000000000002', 'DueToday', false),
  ('de300000-0000-4000-8000-000000000002', 'DueTomorrow', false),
  ('de300000-0000-4000-8000-000000000002', 'Commented', false),
  ('de300000-0000-4000-8000-000000000002', 'DueDateChanged', false),
  ('de300000-0000-4000-8000-000000000002', 'StatusChanged', false),
  ('de300000-0000-4000-8000-000000000002', 'Assigned', false),
  ('de300000-0000-4000-8000-000000000004', 'Assigned', false),
  ('de300000-0000-4000-8000-000000000004', 'StatusChanged', false),
  ('de300000-0000-4000-8000-000000000004', 'DueDateChanged', false),
  ('de300000-0000-4000-8000-000000000004', 'Commented', false),
  ('de300000-0000-4000-8000-000000000004', 'DueTomorrow', false),
  ('de300000-0000-4000-8000-000000000004', 'DueToday', false),
  ('de300000-0000-4000-8000-000000000004', 'Overdue', false),
  ('de300000-0000-4000-8000-000000000004', 'RemindersForWatched', false),
  ('de300000-0000-4000-8000-000000000004', 'Mentioned', false);

INSERT INTO "Boards" ("Id", "Name", "Prefix", "IsArchived", "CreatedAt", "TicketCounter") VALUES
  ('de300000-0000-4000-8000-000000000005', 'Social media', 'SOC', false, now() - interval '14 days 3979 milliseconds', 9),
  ('de300000-0000-4000-8000-000000000006', 'Website', 'WEB', false, now() - interval '14 days 1243 milliseconds', 6),
  ('de300000-0000-4000-8000-000000000007', 'Events', 'EVT', false, now() - interval '14 days 494 milliseconds', 5);

INSERT INTO "Columns" ("Id", "BoardId", "Name", "Category", "Position") VALUES
  ('de300000-0000-4000-8000-000000000008', 'de300000-0000-4000-8000-000000000007', 'Backlog', 'Backlog', 'a0'),
  ('de300000-0000-4000-8000-000000000009', 'de300000-0000-4000-8000-000000000007', 'To Do', 'Unstarted', 'a1'),
  ('de300000-0000-4000-8000-000000000010', 'de300000-0000-4000-8000-000000000007', 'In Progress', 'Started', 'a2'),
  ('de300000-0000-4000-8000-000000000011', 'de300000-0000-4000-8000-000000000007', 'Review', 'Started', 'a3'),
  ('de300000-0000-4000-8000-000000000012', 'de300000-0000-4000-8000-000000000007', 'Done', 'Done', 'a4'),
  ('de300000-0000-4000-8000-000000000013', 'de300000-0000-4000-8000-000000000005', 'Backlog', 'Backlog', 'a0'),
  ('de300000-0000-4000-8000-000000000014', 'de300000-0000-4000-8000-000000000005', 'To Do', 'Unstarted', 'a1'),
  ('de300000-0000-4000-8000-000000000015', 'de300000-0000-4000-8000-000000000005', 'In Progress', 'Started', 'a2'),
  ('de300000-0000-4000-8000-000000000016', 'de300000-0000-4000-8000-000000000005', 'Review', 'Started', 'a3'),
  ('de300000-0000-4000-8000-000000000017', 'de300000-0000-4000-8000-000000000005', 'Done', 'Done', 'a4'),
  ('de300000-0000-4000-8000-000000000018', 'de300000-0000-4000-8000-000000000006', 'Backlog', 'Backlog', 'a0'),
  ('de300000-0000-4000-8000-000000000019', 'de300000-0000-4000-8000-000000000006', 'To Do', 'Unstarted', 'a1'),
  ('de300000-0000-4000-8000-000000000020', 'de300000-0000-4000-8000-000000000006', 'In Progress', 'Started', 'a2'),
  ('de300000-0000-4000-8000-000000000021', 'de300000-0000-4000-8000-000000000006', 'Review', 'Started', 'a3'),
  ('de300000-0000-4000-8000-000000000022', 'de300000-0000-4000-8000-000000000006', 'Done', 'Done', 'a4');

INSERT INTO "BoardMembers" ("BoardId", "UserId", "Role", "AddedAt") VALUES
  ('de300000-0000-4000-8000-000000000007', (SELECT id FROM demo_admin), 'Admin', now() - interval '14 days 494 milliseconds'),
  ('de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'Admin', now() - interval '14 days 474 milliseconds'),
  ('de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'Member', now() - interval '14 days 458 milliseconds'),
  ('de300000-0000-4000-8000-000000000005', (SELECT id FROM demo_admin), 'Admin', now() - interval '14 days 3979 milliseconds'),
  ('de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'Admin', now() - interval '14 days 3757 milliseconds'),
  ('de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'Member', now() - interval '14 days 3725 milliseconds'),
  ('de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'Member', now() - interval '14 days 3705 milliseconds'),
  ('de300000-0000-4000-8000-000000000006', (SELECT id FROM demo_admin), 'Admin', now() - interval '14 days 1243 milliseconds'),
  ('de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'Admin', now() - interval '14 days 1224 milliseconds'),
  ('de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'Member', now() - interval '14 days 1208 milliseconds'),
  ('de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'Member', now() - interval '14 days 1193 milliseconds');

INSERT INTO "Labels" ("Id", "BoardId", "Name", "NormalizedName", "Color", "CreatedAt") VALUES
  ('de300000-0000-4000-8000-000000000023', 'de300000-0000-4000-8000-000000000007', 'Trade fair', 'TRADE FAIR', 'Orange', now() - interval '14 days 444 milliseconds'),
  ('de300000-0000-4000-8000-000000000024', 'de300000-0000-4000-8000-000000000007', 'Print', 'PRINT', 'Amber', now() - interval '14 days 431 milliseconds'),
  ('de300000-0000-4000-8000-000000000025', 'de300000-0000-4000-8000-000000000007', 'Budget', 'BUDGET', 'Gray', now() - interval '14 days 420 milliseconds'),
  ('de300000-0000-4000-8000-000000000026', 'de300000-0000-4000-8000-000000000005', 'Instagram', 'INSTAGRAM', 'Pink', now() - interval '14 days 3645 milliseconds'),
  ('de300000-0000-4000-8000-000000000027', 'de300000-0000-4000-8000-000000000005', 'LinkedIn', 'LINKEDIN', 'Blue', now() - interval '14 days 3526 milliseconds'),
  ('de300000-0000-4000-8000-000000000028', 'de300000-0000-4000-8000-000000000005', 'Video', 'VIDEO', 'Purple', now() - interval '14 days 3511 milliseconds'),
  ('de300000-0000-4000-8000-000000000029', 'de300000-0000-4000-8000-000000000005', 'Urgent fix', 'URGENT FIX', 'Red', now() - interval '14 days 3497 milliseconds'),
  ('de300000-0000-4000-8000-000000000030', 'de300000-0000-4000-8000-000000000006', 'Content', 'CONTENT', 'Teal', now() - interval '14 days 1179 milliseconds'),
  ('de300000-0000-4000-8000-000000000031', 'de300000-0000-4000-8000-000000000006', 'Design', 'DESIGN', 'Indigo', now() - interval '14 days 1165 milliseconds'),
  ('de300000-0000-4000-8000-000000000032', 'de300000-0000-4000-8000-000000000006', 'Bug', 'BUG', 'Red', now() - interval '14 days 1154 milliseconds'),
  ('de300000-0000-4000-8000-000000000033', 'de300000-0000-4000-8000-000000000006', 'SEO', 'SEO', 'Green', now() - interval '14 days 1142 milliseconds');

INSERT INTO "Tickets" ("Id", "BoardId", "ColumnId", "Number", "Title", "DueDate", "Priority", "Position", "IsArchived", "CompletedAt", "CreatedById", "CreatedAt", "UpdatedAt", "Description", "DescriptionText", "ChecklistDone", "ChecklistTotal", "ReporterId") VALUES
  ('de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000010', 1, 'Book the stand for the autumn fair', CURRENT_DATE + 4, 'High', '1', false, NULL, 'de300000-0000-4000-8000-000000000003', now() - interval '8 days 409 milliseconds', now() - interval '8 days 285 milliseconds', '<p>Corner stand if possible. Early price ends this week.</p>', 'Corner stand if possible. Early price ends this week.', 0, 0, 'de300000-0000-4000-8000-000000000003'),
  ('de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000009', 2, 'Order 500 flyers', CURRENT_DATE + 9, 'Medium', '1', false, NULL, 'de300000-0000-4000-8000-000000000001', now() - interval '6 days 265 milliseconds', now() - interval '6 days 221 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000001'),
  ('de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000011', 3, 'Invite list for the open evening', CURRENT_DATE + 2, NULL, '1', false, NULL, 'de300000-0000-4000-8000-000000000003', now() - interval '4 days 206 milliseconds', now() - interval '4 days 137 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000003'),
  ('de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000012', 4, 'Evaluate the summer event', CURRENT_DATE - 8, NULL, '1', false, now() - interval '15 days 19 milliseconds', 'de300000-0000-4000-8000-000000000001', now() - interval '15 days 117 milliseconds', now() - interval '15 days 19 milliseconds', '<p>180 visitors, 35 new contacts.</p>', '180 visitors, 35 new contacts.', 0, 0, 'de300000-0000-4000-8000-000000000001'),
  ('de300000-0000-4000-8000-000000000038', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000008', 5, 'Ideas for the anniversary', NULL, NULL, '1', false, NULL, 'de300000-0000-4000-8000-000000000003', now() - interval '7 days 0 milliseconds', now() - interval '7 days 0 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000003'),
  ('de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000015', 1, 'Teaser video for the spring collection', CURRENT_DATE + 2, 'High', '1', false, NULL, 'de300000-0000-4000-8000-000000000001', now() - interval '8 days 3455 milliseconds', now() - interval '8 days 2147 milliseconds', '<p>Fifteen seconds, vertical. Goes live a week before the launch.</p><ul><li><p>Three product shots</p></li><li><p>Logo in the last two seconds</p></li><li><p>Subtitles</p></li></ul>', 'Fifteen seconds, vertical. Goes live a week before the launch. Three product shots Logo in the last two seconds Subtitles', 0, 0, 'de300000-0000-4000-8000-000000000001'),
  ('de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000016', 2, 'Customer story: bakery Janssens', CURRENT_DATE + 0, 'Medium', '1', false, NULL, 'de300000-0000-4000-8000-000000000002', now() - interval '6 days 2119 milliseconds', now() - interval '6 days 2001 milliseconds', '<p>Interview is done, quotes are approved. Needs a final read.</p>', 'Interview is done, quotes are approved. Needs a final read.', 0, 0, 'de300000-0000-4000-8000-000000000002'),
  ('de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000014', 3, 'Answer the open questions under last week''s post', CURRENT_DATE - 1, 'Urgent', '1', false, NULL, 'de300000-0000-4000-8000-000000000003', now() - interval '4 days 1980 milliseconds', now() - interval '4 days 1875 milliseconds', '<p>About twenty questions on delivery times.</p>', 'About twenty questions on delivery times.', 0, 0, 'de300000-0000-4000-8000-000000000003'),
  ('de300000-0000-4000-8000-000000000042', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000014', 4, 'Plan next month''s posts', CURRENT_DATE + 6, 'Medium', '2', false, NULL, 'de300000-0000-4000-8000-000000000001', now() - interval '9 days 1860 milliseconds', now() - interval '9 days 1817 milliseconds', '<p>Two posts a week per channel.</p>', 'Two posts a week per channel.', 0, 0, 'de300000-0000-4000-8000-000000000001'),
  ('de300000-0000-4000-8000-000000000043', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000014', 5, 'New profile pictures for all channels', NULL, 'Low', '3', false, NULL, 'de300000-0000-4000-8000-000000000002', now() - interval '7 days 1799 milliseconds', now() - interval '7 days 1799 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000002'),
  ('de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000017', 6, 'Poll: which colour should come back?', CURRENT_DATE - 3, NULL, '1', false, now() - interval '11 days 1687 milliseconds', 'de300000-0000-4000-8000-000000000003', now() - interval '11 days 1779 milliseconds', now() - interval '11 days 1687 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000003'),
  ('de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000017', 7, 'Behind the scenes at the photo shoot', CURRENT_DATE - 6, 'Low', '2', false, now() - interval '9 days 1575 milliseconds', 'de300000-0000-4000-8000-000000000001', now() - interval '9 days 1661 milliseconds', now() - interval '9 days 1575 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000001'),
  ('de300000-0000-4000-8000-000000000046', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000013', 8, 'Try short carousels on LinkedIn', NULL, NULL, '1', false, NULL, 'de300000-0000-4000-8000-000000000002', now() - interval '8 days 1555 milliseconds', now() - interval '8 days 1533 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000002'),
  ('de300000-0000-4000-8000-000000000047', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000013', 9, 'Look into working with local creators', NULL, NULL, '2', false, NULL, 'de300000-0000-4000-8000-000000000003', now() - interval '6 days 1519 milliseconds', now() - interval '6 days 1497 milliseconds', '<p>Start with a list of ten names.</p>', 'Start with a list of ten names.', 0, 0, 'de300000-0000-4000-8000-000000000003'),
  ('de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000020', 1, 'New landing page for the spring collection', CURRENT_DATE + 5, 'High', '1', false, NULL, 'de300000-0000-4000-8000-000000000002', now() - interval '8 days 1133 milliseconds', now() - interval '8 days 953 milliseconds', '<h2>Goal</h2><p>One page that leads to the shop.</p><h2>Needed</h2><ul><li><p>Header image</p></li><li><p>Three benefits</p></li><li><p>Newsletter sign-up</p></li></ul>', 'Goal One page that leads to the shop. Needed Header image Three benefits Newsletter sign-up', 0, 0, 'de300000-0000-4000-8000-000000000002'),
  ('de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000019', 2, 'Contact form shows no confirmation', CURRENT_DATE + 1, 'Urgent', '1', false, NULL, 'de300000-0000-4000-8000-000000000001', now() - interval '6 days 930 milliseconds', now() - interval '6 days 862 milliseconds', '<p>The message arrives, but the visitor sees nothing.</p>', 'The message arrives, but the visitor sees nothing.', 0, 0, 'de300000-0000-4000-8000-000000000001'),
  ('de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000021', 3, 'Rewrite the About us page', CURRENT_DATE + 3, 'Medium', '1', false, NULL, 'de300000-0000-4000-8000-000000000004', now() - interval '4 days 847 milliseconds', now() - interval '4 days 756 milliseconds', '<p>Shorter, and with the new team photo.</p>', 'Shorter, and with the new team photo.', 0, 0, 'de300000-0000-4000-8000-000000000004'),
  ('de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000019', 4, 'Page titles and descriptions for the top ten pages', CURRENT_DATE + 12, 'Medium', '2', false, NULL, 'de300000-0000-4000-8000-000000000002', now() - interval '9 days 736 milliseconds', now() - interval '9 days 676 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000002'),
  ('de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000022', 5, 'Compress the images on the home page', CURRENT_DATE - 4, 'Medium', '1', false, now() - interval '13 days 555 milliseconds', 'de300000-0000-4000-8000-000000000001', now() - interval '13 days 657 milliseconds', now() - interval '13 days 555 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000001'),
  ('de300000-0000-4000-8000-000000000053', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000018', 6, 'Dutch and French versions', NULL, NULL, '1', false, NULL, 'de300000-0000-4000-8000-000000000004', now() - interval '5 days 533 milliseconds', now() - interval '5 days 509 milliseconds', NULL, NULL, 0, 0, 'de300000-0000-4000-8000-000000000004');

INSERT INTO "TicketAssignees" ("TicketId", "UserId", "AssignedAt") VALUES
  ('de300000-0000-4000-8000-000000000042', 'de300000-0000-4000-8000-000000000001', now() - interval '9 days 1817 milliseconds'),
  ('de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000004', now() - interval '13 days 628 milliseconds'),
  ('de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000001', now() - interval '4 days 802 milliseconds'),
  ('de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000003', now() - interval '4 days 1916 milliseconds'),
  ('de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000001', now() - interval '4 days 1941 milliseconds'),
  ('de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000003', now() - interval '15 days 71 milliseconds'),
  ('de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000002', now() - interval '6 days 889 milliseconds'),
  ('de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000003', now() - interval '8 days 368 milliseconds'),
  ('de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000001', now() - interval '9 days 703 milliseconds'),
  ('de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000002', now() - interval '11 days 1757 milliseconds'),
  ('de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000003', now() - interval '4 days 184 milliseconds'),
  ('de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000001', now() - interval '4 days 162 milliseconds'),
  ('de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000003', now() - interval '6 days 2074 milliseconds'),
  ('de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000001', now() - interval '6 days 243 milliseconds'),
  ('de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000002', now() - interval '8 days 2614 milliseconds'),
  ('de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000002', now() - interval '8 days 1067 milliseconds'),
  ('de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000004', now() - interval '8 days 1091 milliseconds'),
  ('de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000003', now() - interval '9 days 1639 milliseconds');

INSERT INTO "TicketLabels" ("TicketId", "LabelId") VALUES
  ('de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000031'),
  ('de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000030'),
  ('de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000029'),
  ('de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000026'),
  ('de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000032'),
  ('de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000025'),
  ('de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000023'),
  ('de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000033'),
  ('de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000026'),
  ('de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000027'),
  ('de300000-0000-4000-8000-000000000046', 'de300000-0000-4000-8000-000000000027'),
  ('de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000024'),
  ('de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000028'),
  ('de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000026'),
  ('de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000031'),
  ('de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000030'),
  ('de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000028'),
  ('de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000026'),
  ('de300000-0000-4000-8000-000000000053', 'de300000-0000-4000-8000-000000000030');

INSERT INTO "TicketWatchers" ("TicketId", "UserId", "AddedAt") VALUES
  ('de300000-0000-4000-8000-000000000042', 'de300000-0000-4000-8000-000000000001', now() - interval '9 days 1860 milliseconds'),
  ('de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000001', now() - interval '13 days 657 milliseconds'),
  ('de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000004', now() - interval '13 days 628 milliseconds'),
  ('de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000001', now() - interval '4 days 802 milliseconds'),
  ('de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000004', now() - interval '4 days 847 milliseconds'),
  ('de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000003', now() - interval '4 days 1980 milliseconds'),
  ('de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000001', now() - interval '4 days 1941 milliseconds'),
  ('de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000003', now() - interval '15 days 71 milliseconds'),
  ('de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000001', now() - interval '15 days 117 milliseconds'),
  ('de300000-0000-4000-8000-000000000038', 'de300000-0000-4000-8000-000000000003', now() - interval '7 days 0 milliseconds'),
  ('de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000001', now() - interval '6 days 930 milliseconds'),
  ('de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000002', now() - interval '6 days 889 milliseconds'),
  ('de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000003', now() - interval '8 days 409 milliseconds'),
  ('de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000001', now() - interval '9 days 703 milliseconds'),
  ('de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000002', now() - interval '9 days 736 milliseconds'),
  ('de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000003', now() - interval '11 days 1779 milliseconds'),
  ('de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000002', now() - interval '11 days 1757 milliseconds'),
  ('de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000003', now() - interval '4 days 206 milliseconds'),
  ('de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000001', now() - interval '4 days 162 milliseconds'),
  ('de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000003', now() - interval '6 days 2074 milliseconds'),
  ('de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000002', now() - interval '6 days 2119 milliseconds'),
  ('de300000-0000-4000-8000-000000000046', 'de300000-0000-4000-8000-000000000002', now() - interval '8 days 1555 milliseconds'),
  ('de300000-0000-4000-8000-000000000047', 'de300000-0000-4000-8000-000000000003', now() - interval '6 days 1519 milliseconds'),
  ('de300000-0000-4000-8000-000000000043', 'de300000-0000-4000-8000-000000000002', now() - interval '7 days 1799 milliseconds'),
  ('de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000001', now() - interval '6 days 265 milliseconds'),
  ('de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000001', now() - interval '8 days 3455 milliseconds'),
  ('de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000002', now() - interval '8 days 2614 milliseconds'),
  ('de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000002', now() - interval '8 days 1133 milliseconds'),
  ('de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000004', now() - interval '8 days 1091 milliseconds'),
  ('de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000003', now() - interval '9 days 1639 milliseconds'),
  ('de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000001', now() - interval '9 days 1661 milliseconds'),
  ('de300000-0000-4000-8000-000000000053', 'de300000-0000-4000-8000-000000000004', now() - interval '5 days 533 milliseconds');

INSERT INTO "Comments" ("Id", "TicketId", "AuthorId", "Body", "CreatedAt", "NotifiedMentions") VALUES
  ('de300000-0000-4000-8000-000000000054', 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000001', '<p>Can we keep the text out of the top 10%? The app covers it.</p>', now() - interval '8 days 2366 milliseconds', '{}'),
  ('de300000-0000-4000-8000-000000000055', 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000002', '<p>Yes, moved it down. New version this afternoon.</p>', now() - interval '8 days 2227 milliseconds', '{}'),
  ('de300000-0000-4000-8000-000000000056', 'de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000003', '<p>Photos are in the shared folder.</p>', now() - interval '6 days 2028 milliseconds', '{}'),
  ('de300000-0000-4000-8000-000000000057', 'de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000001', '<p>412 votes, green won.</p>', now() - interval '11 days 1713 milliseconds', '{}'),
  ('de300000-0000-4000-8000-000000000058', 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000004', '<p>First design is ready, I''d like your view on the header.</p>', now() - interval '8 days 1010 milliseconds', '{}'),
  ('de300000-0000-4000-8000-000000000059', 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000002', '<p>Looks good. Could the button stand out more?</p>', now() - interval '8 days 980 milliseconds', '{}'),
  ('de300000-0000-4000-8000-000000000060', 'de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000002', '<p>Loads twice as fast now, thanks!</p>', now() - interval '13 days 581 milliseconds', '{}'),
  ('de300000-0000-4000-8000-000000000061', 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000001', '<p>Budget is approved.</p>', now() - interval '8 days 310 milliseconds', '{}');
-- What the search looks in: the comment without its tags.
UPDATE "Comments" SET "BodyText" = regexp_replace("Body", '<[^>]*>', '', 'g') WHERE "Id"::text LIKE 'de300000-%';

INSERT INTO "TicketActivity" ("Id", "Step", "TicketId", "BoardId", "ActorId", "Type", "OldValue", "NewValue", "CreatedAt") VALUES
  ('de300000-0000-4000-8000-000000000062', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'Created', NULL, 'Teaser video for the spring collection', now() - interval '8 days 3455 milliseconds'),
  ('de300000-0000-4000-8000-000000000063', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'DescriptionChanged', NULL, NULL, now() - interval '8 days 2697 milliseconds'),
  ('de300000-0000-4000-8000-000000000064', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'AssigneeAdded', NULL, 'Milan Peeters', now() - interval '8 days 2614 milliseconds'),
  ('de300000-0000-4000-8000-000000000065', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'LabelAdded', NULL, 'Instagram', now() - interval '8 days 2445 milliseconds'),
  ('de300000-0000-4000-8000-000000000066', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'LabelAdded', NULL, 'Video', now() - interval '8 days 2403 milliseconds'),
  ('de300000-0000-4000-8000-000000000067', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'CommentAdded', NULL, NULL, now() - interval '8 days 2366 milliseconds'),
  ('de300000-0000-4000-8000-000000000068', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'CommentAdded', NULL, NULL, now() - interval '8 days 2227 milliseconds'),
  ('de300000-0000-4000-8000-000000000069', 0, 'de300000-0000-4000-8000-000000000039', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'StatusChanged', 'To Do', 'In Progress', now() - interval '8 days 2147 milliseconds'),
  ('de300000-0000-4000-8000-000000000070', 0, 'de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'Created', NULL, 'Customer story: bakery Janssens', now() - interval '6 days 2119 milliseconds'),
  ('de300000-0000-4000-8000-000000000071', 0, 'de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'DescriptionChanged', NULL, NULL, now() - interval '6 days 2096 milliseconds'),
  ('de300000-0000-4000-8000-000000000072', 0, 'de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'AssigneeAdded', NULL, 'Sara Claes', now() - interval '6 days 2074 milliseconds'),
  ('de300000-0000-4000-8000-000000000073', 0, 'de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'LabelAdded', NULL, 'LinkedIn', now() - interval '6 days 2047 milliseconds'),
  ('de300000-0000-4000-8000-000000000074', 0, 'de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'CommentAdded', NULL, NULL, now() - interval '6 days 2028 milliseconds'),
  ('de300000-0000-4000-8000-000000000075', 0, 'de300000-0000-4000-8000-000000000040', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'StatusChanged', 'To Do', 'Review', now() - interval '6 days 2001 milliseconds'),
  ('de300000-0000-4000-8000-000000000076', 0, 'de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'Created', NULL, 'Answer the open questions under last week''s post', now() - interval '4 days 1980 milliseconds'),
  ('de300000-0000-4000-8000-000000000077', 0, 'de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'DescriptionChanged', NULL, NULL, now() - interval '4 days 1960 milliseconds'),
  ('de300000-0000-4000-8000-000000000078', 0, 'de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'AssigneeAdded', NULL, 'Lena Vos', now() - interval '4 days 1941 milliseconds'),
  ('de300000-0000-4000-8000-000000000079', 0, 'de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'AssigneeAdded', NULL, 'Sara Claes', now() - interval '4 days 1916 milliseconds'),
  ('de300000-0000-4000-8000-000000000080', 0, 'de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'LabelAdded', NULL, 'Instagram', now() - interval '4 days 1894 milliseconds'),
  ('de300000-0000-4000-8000-000000000081', 0, 'de300000-0000-4000-8000-000000000041', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'LabelAdded', NULL, 'Urgent fix', now() - interval '4 days 1875 milliseconds'),
  ('de300000-0000-4000-8000-000000000082', 0, 'de300000-0000-4000-8000-000000000042', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'Created', NULL, 'Plan next month''s posts', now() - interval '9 days 1860 milliseconds'),
  ('de300000-0000-4000-8000-000000000083', 0, 'de300000-0000-4000-8000-000000000042', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'DescriptionChanged', NULL, NULL, now() - interval '9 days 1838 milliseconds'),
  ('de300000-0000-4000-8000-000000000084', 0, 'de300000-0000-4000-8000-000000000042', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'AssigneeAdded', NULL, 'Lena Vos', now() - interval '9 days 1817 milliseconds'),
  ('de300000-0000-4000-8000-000000000085', 0, 'de300000-0000-4000-8000-000000000043', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'Created', NULL, 'New profile pictures for all channels', now() - interval '7 days 1799 milliseconds'),
  ('de300000-0000-4000-8000-000000000086', 0, 'de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'Created', NULL, 'Poll: which colour should come back?', now() - interval '11 days 1779 milliseconds'),
  ('de300000-0000-4000-8000-000000000087', 0, 'de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'AssigneeAdded', NULL, 'Milan Peeters', now() - interval '11 days 1757 milliseconds'),
  ('de300000-0000-4000-8000-000000000088', 0, 'de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'LabelAdded', NULL, 'Instagram', now() - interval '11 days 1732 milliseconds'),
  ('de300000-0000-4000-8000-000000000089', 0, 'de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'CommentAdded', NULL, NULL, now() - interval '11 days 1713 milliseconds'),
  ('de300000-0000-4000-8000-000000000090', 0, 'de300000-0000-4000-8000-000000000044', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'StatusChanged', 'To Do', 'Done', now() - interval '11 days 1687 milliseconds'),
  ('de300000-0000-4000-8000-000000000091', 0, 'de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'Created', NULL, 'Behind the scenes at the photo shoot', now() - interval '9 days 1661 milliseconds'),
  ('de300000-0000-4000-8000-000000000092', 0, 'de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'AssigneeAdded', NULL, 'Sara Claes', now() - interval '9 days 1639 milliseconds'),
  ('de300000-0000-4000-8000-000000000093', 0, 'de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'LabelAdded', NULL, 'Instagram', now() - interval '9 days 1614 milliseconds'),
  ('de300000-0000-4000-8000-000000000094', 0, 'de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'LabelAdded', NULL, 'Video', now() - interval '9 days 1595 milliseconds'),
  ('de300000-0000-4000-8000-000000000095', 0, 'de300000-0000-4000-8000-000000000045', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'StatusChanged', 'To Do', 'Done', now() - interval '9 days 1575 milliseconds'),
  ('de300000-0000-4000-8000-000000000096', 0, 'de300000-0000-4000-8000-000000000046', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'Created', NULL, 'Try short carousels on LinkedIn', now() - interval '8 days 1555 milliseconds'),
  ('de300000-0000-4000-8000-000000000097', 0, 'de300000-0000-4000-8000-000000000046', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000002', 'LabelAdded', NULL, 'LinkedIn', now() - interval '8 days 1533 milliseconds'),
  ('de300000-0000-4000-8000-000000000098', 0, 'de300000-0000-4000-8000-000000000047', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'Created', NULL, 'Look into working with local creators', now() - interval '6 days 1519 milliseconds'),
  ('de300000-0000-4000-8000-000000000099', 0, 'de300000-0000-4000-8000-000000000047', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000003', 'DescriptionChanged', NULL, NULL, now() - interval '6 days 1497 milliseconds'),
  ('de300000-0000-4000-8000-000000000100', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'Created', NULL, 'New landing page for the spring collection', now() - interval '8 days 1133 milliseconds'),
  ('de300000-0000-4000-8000-000000000101', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'DescriptionChanged', NULL, NULL, now() - interval '8 days 1110 milliseconds'),
  ('de300000-0000-4000-8000-000000000102', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'AssigneeAdded', NULL, 'Noor (Studio Kade)', now() - interval '8 days 1091 milliseconds'),
  ('de300000-0000-4000-8000-000000000103', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'AssigneeAdded', NULL, 'Milan Peeters', now() - interval '8 days 1067 milliseconds'),
  ('de300000-0000-4000-8000-000000000104', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'LabelAdded', NULL, 'Design', now() - interval '8 days 1045 milliseconds'),
  ('de300000-0000-4000-8000-000000000105', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'LabelAdded', NULL, 'Content', now() - interval '8 days 1026 milliseconds'),
  ('de300000-0000-4000-8000-000000000106', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'CommentAdded', NULL, NULL, now() - interval '8 days 1010 milliseconds'),
  ('de300000-0000-4000-8000-000000000107', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'CommentAdded', NULL, NULL, now() - interval '8 days 980 milliseconds'),
  ('de300000-0000-4000-8000-000000000108', 0, 'de300000-0000-4000-8000-000000000048', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'StatusChanged', 'To Do', 'In Progress', now() - interval '8 days 953 milliseconds'),
  ('de300000-0000-4000-8000-000000000109', 0, 'de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'Created', NULL, 'Contact form shows no confirmation', now() - interval '6 days 930 milliseconds'),
  ('de300000-0000-4000-8000-000000000110', 0, 'de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'DescriptionChanged', NULL, NULL, now() - interval '6 days 909 milliseconds'),
  ('de300000-0000-4000-8000-000000000111', 0, 'de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'AssigneeAdded', NULL, 'Milan Peeters', now() - interval '6 days 889 milliseconds'),
  ('de300000-0000-4000-8000-000000000112', 0, 'de300000-0000-4000-8000-000000000049', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'LabelAdded', NULL, 'Bug', now() - interval '6 days 862 milliseconds'),
  ('de300000-0000-4000-8000-000000000113', 0, 'de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'Created', NULL, 'Rewrite the About us page', now() - interval '4 days 847 milliseconds'),
  ('de300000-0000-4000-8000-000000000114', 0, 'de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'DescriptionChanged', NULL, NULL, now() - interval '4 days 823 milliseconds'),
  ('de300000-0000-4000-8000-000000000115', 0, 'de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'AssigneeAdded', NULL, 'Lena Vos', now() - interval '4 days 802 milliseconds'),
  ('de300000-0000-4000-8000-000000000116', 0, 'de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'LabelAdded', NULL, 'Content', now() - interval '4 days 775 milliseconds'),
  ('de300000-0000-4000-8000-000000000117', 0, 'de300000-0000-4000-8000-000000000050', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'StatusChanged', 'To Do', 'Review', now() - interval '4 days 756 milliseconds'),
  ('de300000-0000-4000-8000-000000000118', 0, 'de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'Created', NULL, 'Page titles and descriptions for the top ten pages', now() - interval '9 days 736 milliseconds'),
  ('de300000-0000-4000-8000-000000000119', 0, 'de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'AssigneeAdded', NULL, 'Lena Vos', now() - interval '9 days 703 milliseconds'),
  ('de300000-0000-4000-8000-000000000120', 0, 'de300000-0000-4000-8000-000000000051', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'LabelAdded', NULL, 'SEO', now() - interval '9 days 676 milliseconds'),
  ('de300000-0000-4000-8000-000000000121', 0, 'de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'Created', NULL, 'Compress the images on the home page', now() - interval '13 days 657 milliseconds'),
  ('de300000-0000-4000-8000-000000000122', 0, 'de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'AssigneeAdded', NULL, 'Noor (Studio Kade)', now() - interval '13 days 628 milliseconds'),
  ('de300000-0000-4000-8000-000000000123', 0, 'de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000001', 'LabelAdded', NULL, 'Design', now() - interval '13 days 598 milliseconds'),
  ('de300000-0000-4000-8000-000000000124', 0, 'de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000002', 'CommentAdded', NULL, NULL, now() - interval '13 days 581 milliseconds'),
  ('de300000-0000-4000-8000-000000000125', 0, 'de300000-0000-4000-8000-000000000052', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'StatusChanged', 'To Do', 'Done', now() - interval '13 days 555 milliseconds'),
  ('de300000-0000-4000-8000-000000000126', 0, 'de300000-0000-4000-8000-000000000053', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'Created', NULL, 'Dutch and French versions', now() - interval '5 days 533 milliseconds'),
  ('de300000-0000-4000-8000-000000000127', 0, 'de300000-0000-4000-8000-000000000053', 'de300000-0000-4000-8000-000000000006', 'de300000-0000-4000-8000-000000000004', 'LabelAdded', NULL, 'Content', now() - interval '5 days 509 milliseconds'),
  ('de300000-0000-4000-8000-000000000128', 0, 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'Created', NULL, 'Book the stand for the autumn fair', now() - interval '8 days 409 milliseconds'),
  ('de300000-0000-4000-8000-000000000129', 0, 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'DescriptionChanged', NULL, NULL, now() - interval '8 days 388 milliseconds'),
  ('de300000-0000-4000-8000-000000000130', 0, 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'AssigneeAdded', NULL, 'Sara Claes', now() - interval '8 days 368 milliseconds'),
  ('de300000-0000-4000-8000-000000000131', 0, 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'LabelAdded', NULL, 'Trade fair', now() - interval '8 days 346 milliseconds'),
  ('de300000-0000-4000-8000-000000000132', 0, 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'LabelAdded', NULL, 'Budget', now() - interval '8 days 328 milliseconds'),
  ('de300000-0000-4000-8000-000000000133', 0, 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'CommentAdded', NULL, NULL, now() - interval '8 days 310 milliseconds'),
  ('de300000-0000-4000-8000-000000000134', 0, 'de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'StatusChanged', 'To Do', 'In Progress', now() - interval '8 days 285 milliseconds'),
  ('de300000-0000-4000-8000-000000000135', 0, 'de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'Created', NULL, 'Order 500 flyers', now() - interval '6 days 265 milliseconds'),
  ('de300000-0000-4000-8000-000000000136', 0, 'de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'AssigneeAdded', NULL, 'Lena Vos', now() - interval '6 days 243 milliseconds'),
  ('de300000-0000-4000-8000-000000000137', 0, 'de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'LabelAdded', NULL, 'Print', now() - interval '6 days 221 milliseconds'),
  ('de300000-0000-4000-8000-000000000138', 0, 'de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'Created', NULL, 'Invite list for the open evening', now() - interval '4 days 206 milliseconds'),
  ('de300000-0000-4000-8000-000000000139', 0, 'de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'AssigneeAdded', NULL, 'Sara Claes', now() - interval '4 days 184 milliseconds'),
  ('de300000-0000-4000-8000-000000000140', 0, 'de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'AssigneeAdded', NULL, 'Lena Vos', now() - interval '4 days 162 milliseconds'),
  ('de300000-0000-4000-8000-000000000141', 0, 'de300000-0000-4000-8000-000000000036', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'StatusChanged', 'To Do', 'Review', now() - interval '4 days 137 milliseconds'),
  ('de300000-0000-4000-8000-000000000142', 0, 'de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'Created', NULL, 'Evaluate the summer event', now() - interval '15 days 117 milliseconds'),
  ('de300000-0000-4000-8000-000000000143', 0, 'de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'DescriptionChanged', NULL, NULL, now() - interval '15 days 91 milliseconds'),
  ('de300000-0000-4000-8000-000000000144', 0, 'de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000001', 'AssigneeAdded', NULL, 'Sara Claes', now() - interval '15 days 71 milliseconds'),
  ('de300000-0000-4000-8000-000000000145', 0, 'de300000-0000-4000-8000-000000000037', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'StatusChanged', 'To Do', 'Done', now() - interval '15 days 19 milliseconds'),
  ('de300000-0000-4000-8000-000000000146', 0, 'de300000-0000-4000-8000-000000000038', 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'Created', NULL, 'Ideas for the anniversary', now() - interval '7 days 0 milliseconds');

INSERT INTO "RecurringTasks" ("Id", "BoardId", "ColumnId", "Title", "Priority", "Frequency", "Interval", "Weekdays", "StartDate", "NextRunDate", "IsPaused", "CreatedById", "CreatedAt", "UpdatedAt") VALUES
  ('de300000-0000-4000-8000-000000000147', 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000014', 'Weekly social media numbers', 'Medium', 'Weekly', 1, 1, CURRENT_DATE + 1, CURRENT_DATE + 7, false, (SELECT id FROM demo_admin), now() - interval '14 days 1446 milliseconds', now() - interval '14 days 1419 milliseconds');

INSERT INTO "RecurringTaskAssignees" ("RecurringTaskId", "UserId") VALUES
  ('de300000-0000-4000-8000-000000000147', 'de300000-0000-4000-8000-000000000003');

INSERT INTO "RecurringTaskLabels" ("RecurringTaskId", "LabelId") VALUES
  ('de300000-0000-4000-8000-000000000147', 'de300000-0000-4000-8000-000000000027');

-- Two fields of its own on the Events board, filled in on two tickets.
INSERT INTO "CustomFields" ("Id", "BoardId", "Name", "NormalizedName", "Type", "CreatedAt") VALUES
  ('de300000-0000-4000-8000-000000000201', 'de300000-0000-4000-8000-000000000007', 'Budget', 'BUDGET', 'Number', now() - interval '14 days'),
  ('de300000-0000-4000-8000-000000000202', 'de300000-0000-4000-8000-000000000007', 'Supplier', 'SUPPLIER', 'Dropdown', now() - interval '13 days');
INSERT INTO "CustomFieldOptions" ("Id", "FieldId", "Name", "NormalizedName", "Position") VALUES
  ('de300000-0000-4000-8000-000000000203', 'de300000-0000-4000-8000-000000000202', 'Print shop', 'PRINT SHOP', 0),
  ('de300000-0000-4000-8000-000000000204', 'de300000-0000-4000-8000-000000000202', 'Caterer', 'CATERER', 1),
  ('de300000-0000-4000-8000-000000000205', 'de300000-0000-4000-8000-000000000202', 'Venue', 'VENUE', 2);
INSERT INTO "TicketFieldValues" ("TicketId", "FieldId", "Value", "OptionId") VALUES
  ('de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000201', '1850', NULL),
  ('de300000-0000-4000-8000-000000000034', 'de300000-0000-4000-8000-000000000202', NULL, 'de300000-0000-4000-8000-000000000205'),
  ('de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000201', '245.5', NULL),
  ('de300000-0000-4000-8000-000000000035', 'de300000-0000-4000-8000-000000000202', NULL, 'de300000-0000-4000-8000-000000000203');

-- Two texts to start a description from, on the Social media board.
INSERT INTO "DescriptionTemplates" ("Id", "BoardId", "Name", "NormalizedName", "Body", "CreatedAt") VALUES
  ('de300000-0000-4000-8000-000000000211', 'de300000-0000-4000-8000-000000000005', 'Campaign', 'CAMPAIGN', '<h2>Goal</h2><p>What should people do after seeing this?</p><h2>Audience</h2><p></p><h2>Channels and dates</h2><ul><li><p></p></li></ul>', now() - interval '14 days'),
  ('de300000-0000-4000-8000-000000000212', 'de300000-0000-4000-8000-000000000005', 'Post', 'POST', '<p><strong>Channel:</strong></p><p><strong>Text:</strong></p><ul data-type="taskList"><li data-type="taskItem" data-checked="false"><p>Picture with alt text</p></li><li data-type="taskItem" data-checked="false"><p>Link checked</p></li><li data-type="taskItem" data-checked="false"><p>Read by someone else</p></li></ul>', now() - interval '13 days');

-- Changes to the boards themselves, for the Activity page.
INSERT INTO "BoardActivity" ("Id", "Step", "BoardId", "ActorId", "Subject", "Action", "Detail", "Name", "OldValue", "NewValue", "CreatedAt") VALUES
  ('de300000-0000-4000-8000-000000000221', 0, 'de300000-0000-4000-8000-000000000005', (SELECT id FROM demo_admin), 'Board', 'Added', NULL, 'Social media', NULL, NULL, now() - interval '14 days 3979 milliseconds'),
  ('de300000-0000-4000-8000-000000000222', 0, 'de300000-0000-4000-8000-000000000005', (SELECT id FROM demo_admin), 'Member', 'Added', NULL, (SELECT "DisplayName" FROM "Users" WHERE "Id" = 'de300000-0000-4000-8000-000000000001'), NULL, 'Member', now() - interval '14 days 3757 milliseconds'),
  ('de300000-0000-4000-8000-000000000223', 0, 'de300000-0000-4000-8000-000000000005', (SELECT id FROM demo_admin), 'Member', 'Changed', 'Role', (SELECT "DisplayName" FROM "Users" WHERE "Id" = 'de300000-0000-4000-8000-000000000001'), 'Member', 'Admin', now() - interval '13 days'),
  ('de300000-0000-4000-8000-000000000224', 0, 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'Label', 'Renamed', NULL, 'Video', 'Videos', 'Video', now() - interval '6 days'),
  ('de300000-0000-4000-8000-000000000225', 0, 'de300000-0000-4000-8000-000000000005', 'de300000-0000-4000-8000-000000000001', 'Column', 'Changed', 'Category', 'Review', 'Unstarted', 'Started', now() - interval '3 days'),
  ('de300000-0000-4000-8000-000000000226', 0, 'de300000-0000-4000-8000-000000000005', (SELECT id FROM demo_admin), 'Template', 'Added', NULL, 'Post', NULL, NULL, now() - interval '1 day'),
  ('de300000-0000-4000-8000-000000000227', 0, 'de300000-0000-4000-8000-000000000007', (SELECT id FROM demo_admin), 'Field', 'Added', NULL, 'Budget', NULL, 'Number', now() - interval '14 days'),
  ('de300000-0000-4000-8000-000000000228', 0, 'de300000-0000-4000-8000-000000000007', 'de300000-0000-4000-8000-000000000003', 'Field', 'Changed', 'Option', 'Supplier', NULL, 'Venue', now() - interval '12 days');

-- A few for you, so My tasks isn't empty.
INSERT INTO "TicketAssignees" ("TicketId", "UserId", "AssignedAt") SELECT t::uuid, id, now() FROM demo_admin, (VALUES ('de300000-0000-4000-8000-000000000041'), ('de300000-0000-4000-8000-000000000049'), ('de300000-0000-4000-8000-000000000035')) v(t) ON CONFLICT DO NOTHING;
INSERT INTO "TicketWatchers" ("TicketId", "UserId", "AddedAt") SELECT t::uuid, id, now() FROM demo_admin, (VALUES ('de300000-0000-4000-8000-000000000041'), ('de300000-0000-4000-8000-000000000049'), ('de300000-0000-4000-8000-000000000035')) v(t) ON CONFLICT DO NOTHING;

COMMIT;
\echo Demo data added.
