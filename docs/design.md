# HouseChat: design (MVP)

Status: approved; M0 and M1 built, M2 in progress · 2026-11-30

## 1. What it is

HouseChat gives every real-estate project and every individual property exactly one page, and puts a discussion under it. Think Instagram-style posts, not a classifieds portal: one card per place in a clean feed, with the people involved (residents, owners, tenants, booked buyers, house hunters, and later builders) talking underneath.

The problem it fixes: portals like 99acres make one page per *ad*. The sample 99acres listing shows "Geras Planet of Joy Rent: 146 Properties". That's 146 fragmented pages for one society, each with about 30 flat fields, repeated dealer calls to action, and gated photos. Conversation about the place has no home.

### Principles

1. **One place, one post.** The database enforces identity; the UI never offers a way to create a second post.
2. **Chat is the product.** No offers, prices, or broker listings in the MVP.
3. **Calm by default.** Few fields, grouped and collapsed. No ads, no lead-capture popups.
4. **Who's speaking matters.** Every post carries the author's relation to the place (owner, tenant, booked buyer, and so on).
5. **Private by default.** Flat numbers are never shown publicly.

## 2. MVP scope

**In**
- Pune, starting with 2 or 3 micro-markets (Kharadi, Wagholi, Hinjewadi).
- Under-construction projects seeded from MahaRERA.
- Flats inside those projects, created by users on demand.
- Feed, search, project page, property page.
- Join a page with a role, post, reply, mark posts helpful.
- Group-deal posts with an "I'm in" count.
- A photo carousel on every page, and photos in chat messages and reviews.
- Add a place, with the duplicate check described in section 5.
- Report a duplicate, and a moderator queue to merge.
- Google sign-in through Firebase Auth. Phone sign-in comes later.
- Installable web app (PWA).

**Out (designed for, built later)**
- Verified owners and builder officials (section 4.4).
- Native app (MAUI).
- Old and unregistered societies, and independent houses at scale.
- Monetisation.
- Rent and sale offers.

## 3. Information architecture

```
Locality ── Project (society / township)  ── one page, fixed topic threads + a Board of petitions
                 └── Property (a flat)    ── one page, 1 thread with tagged posts
          └── Property (independent house / plot, later)
```

### 3.1 Threads: the hybrid model

| Page | Threads | Why |
|---|---|---|
| Project | Owners · House hunters · Construction and handover · Group deals · Issues and maintenance · Reviews · Residents (after possession), plus the Board (section 3.5) | Enough traffic to need separation. The set is fixed so users can't fragment it. |
| Property | One "Discussion" thread. Posts are tagged review, question, update, or comment, with filter chips. | Low traffic. Splitting it would leave empty rooms. |

- **Reviews:** one rated review (1 to 5 stars) per user per page. Users can edit their review but can't stack a second one.
- **Group deals:** a post kind with a live "I'm in" count. Coordination (vendor quotes and so on) happens in replies.
- **Replies:** one level deep, as on Instagram. Deeper nesting hurts readability on mobile.

### 3.2 Screens

The approved mockups are from the 2026-11-29 discussion; the chat-first layout was approved the same day.

1. **Feed:** two top-level views, Projects and Homes, never mixed (a home belongs to a project, so mixing repeats places). Stage (Under construction, Ready to move) and locality filters exist but their chips are switched off for now (`ShowFilters` in `Feed.razor`); old `?s=` and `?l=` links still filter. Cards show a title band in the place's colour, status chips, counts, and the latest post. Search covers name, locality, builder, and RERA number. Cards sit in columns on wide screens.
2. **Project:** arriving at `/p/{slug}` shows the full header (cover, RERA badge, possession, % built, rating) above tabs Discuss · Details · Units · People. Discuss shows the Board ("Board · 2 open") above the topics, listed like a chat list (latest message, time, count). Opening a tab or topic collapses the header into a one-line bar with ← back and ⓘ details.
3. **Topic chat** (`/p/{slug}/t/{topic}`): full-screen, WhatsApp-style. Oldest at the top, newest at the bottom, opened scrolled to the bottom; day separators; a reply is a new message quoting what it answers; composer pinned at the bottom. Reviews are the exception: rated cards, most helpful first.
4. **Property:** same two states as a project. Both kinds of page open with a swipeable photo carousel (back button over the photos). `/p/{slug}` shows the full header ("Tower C · floor 12 · 3 BHK", never the flat number), tabs Discuss · Details · People, and the latest few messages. Opening a tab collapses the header; Discuss becomes the full-screen chat.
5. **Layout by width:** phone, one column. From 768px, the feed list sits on the left as a chat list (WhatsApp Web). From 1100px, a third column on the right shows the page's summary and links, replacing ⓘ.
6. **Back:** returns to the previous page on this site (browser history). Switching tabs or topics inside a page replaces the history entry, so one back leaves the section. With no history (a shared link), it goes up one level instead: section → page → feed.
7. **Add a place:** pick the type, then enter the society, tower, and flat number. The duplicate check runs live as the user types and sends them to the existing page if one exists. A new project also asks for its builder(s): type-ahead over existing builders (same duplicate rules), lead first, with an optional role such as "JV partner".
8. **Home page:** a city picker in the top bar (cities that have places, then "More cities coming soon"); a featured carousel of projects and homes, ordered by moderators, shown on the plain first page only. Featuring is editorial; if it is ever sold, paid slots must be labelled.
9. **Builder page** (`/b/{slug}`): the builder's projects with RERA delay status, average rating across its projects, and post counts. Project pages show builders as chips ("Built by"); search offers matching builders above projects.
10. **Report duplicate:** a bottom sheet from the ⋯ menu that finds the other page, takes an optional note, and sends the report.
11. **Profile** (`/me`): your display name (your Google name by default, editable any time; not unique), and "Your pages" with your role on each, where you can change your role or leave. Home pages that are still private show a "Private · Publish" tag.

### 3.4 Joining, units and your private home page (decided 2026-11-30)

- **Read freely, join to take part.** Anyone can read a published page. Posting, replying, reacting, voting and starting polls need a membership on that page. Without one, the composer is replaced by "Join to take part".
- **Join sheet:** "How are you connected?" with six self-declared roles: existing buyer, prospective buyer, tenant / resident, builder rep, bank / finance, broker. They show as a plain badge on posts; only verification (section 4.4) adds the ✓. Brokers are labelled as brokers; there are still no listings or offers.
- **Existing buyers give their unit:** a tower, then a flat number, picked from the project's unit list (`project_units`). If the project has no units listed yet, the buyer joins without one and can add it later from their profile. The flat number is never shown: the sheet says the page will read "Tower C · floor 12 · 3 BHK".
- **Tenants and residents give their flat too,** from the same picker, when the project has a unit list. It is kept privately on their membership (`memberships.unit_id`). It is not a claim: no home page, no access to the owners' private page, notes or photos, no approval, and never shown. Changing role to existing buyer or tenant / resident asks for the flat the same way (preselected if you already gave it). Switching away from tenant clears it; switching away from existing buyer keeps your claims.
- **Unit list:** moderators fill it in the console, with a per-tower generator (floors from–to, flats per floor, a numbering pattern such as `{floor}{nn}` giving 1201–1204, optional config) plus edits and JSON import. MahaRERA's unit details are behind a CAPTCHA, so they aren't ingested.
- **Claiming a unit creates its home page, private.** On the first claim, the flat's home page (`places` kind `property`, under the project) is created with `is_published = false`, and the claimant also becomes a member there with the same role. Several people may claim one unit (co-owners). The first claim is accepted at once; a later claim waits until a current claimant accepts it (on the home page or `/me`), because claims aren't verified. Moderators can see every claim and accept or decline one to settle a dispute. Until accepted, the newcomer is told their claim is waiting and sees only what the public sees. Accepted claimants share the page.
- **While private,** only accepted claimants can see the page. To anyone else it is "not found", and it isn't in the feed, search, counts or the project's Units tab. Its discussion is closed.
- **Notice after joining:** "Your home has its own page" with **Open your home page** and **Publish now**, and the line "You can publish it later from the page or your profile". There's no email and no notifications bell.
- **Publish and unpublish:** any claimant can publish; the other claimants see "Published by <name>" on the page. Any claimant can make it private again at any time, which hides it and everyone's posts on it until it's published again.
- **Personal record:** claimants can keep the flat's details (config, carpet area, facing, floor), which are shown once published, plus private notes and private photos (JPEG/PNG, 5 MB each, location data removed). Notes and photos are only ever shown to accepted claimants, even after publishing; each person edits or deletes only their own.
- **Member photos in chat and reviews:** up to 4 per message, 5 MB each, location data removed. Page carousel photos stay moderator-only for now.
- **Polls:** any member of the page can start one; any member can vote.
- **Live updates:** an in-process event bus per page pushes new posts, reactions and poll votes to open chats over the Blazor Server circuit. The standalone SignalR hub (section 6.3) is added with the MAUI app.

### 3.3 Details: grouped, not a wall of fields

| Group | Project | Property |
|---|---|---|
| Overview | Config (2/3 BHK), towers, units, land area, possession | Config, carpet area, facing, floor band |
| Construction | RERA %, quarterly updates, revised dates | n/a |
| Legal | RERA number, promoter, approvals | n/a (inherits from the project) |
| Amenities | Collapsed checklist | n/a (inherits) |

Each group is a collapsed `<details>` section. Every fact shows where it came from: "From MahaRERA, 2026-10-14", or "Added by @user".

### 3.5 Topics, posting policy and petitions (decided 2026-11-30)

**Topics.** General is split in two, because owners and people considering buying need different conversations:
- **Owners:** owners of flats (role existing buyer; self-declared for now, until claim verification is built).
- **House hunters:** people considering buying, answered by owners and residents. It's the only topic brokers and bank / finance can post in, and they're labelled there. Offers and listings stay out of scope.
- **Residents:** owner-occupiers and tenants together, for daily life. It appears once the project's stage is Ready to move, or when a moderator turns it on for a project handing over in phases.
- Existing General posts move to Owners if the author is an existing buyer, otherwise to House hunters.

**Everyone can read every topic. Who can post where is a policy, not code.** Each cell is *post*, *questions only*, or *read only*. The defaults:

| Topic | Existing buyer | Tenant / resident | Prospective buyer | Builder rep | Broker | Bank / finance |
|---|---|---|---|---|---|---|
| Owners | post | | | | | |
| House hunters | post | post | post | post | post | post |
| Construction and handover | post | | questions only | post | | |
| Group deals | post | post | | | | |
| Issues and maintenance | post | post | | post | | |
| Reviews | post | post | | | | |
| Residents | post | post | | post | | |
| Start a petition | ✓ | | | | | |
| May sign a petition (the most an organiser can allow) | ✓ | ✓ | ✓ | | | |

- Moderators change the policy at any time in the console (`/admin/policy`): a grid of topic × role, click a cell to cycle. Replies follow the same rule as posts. A change applies at once; existing posts stay.
- The policy table carries an optional project id, so a later per-project override (perhaps set by a project's own admin) needs no schema change. For now there is only the global policy.
- Property pages keep their single Discussion thread, open to any member.
- **Questions only** means: a top-level question in that topic, and replies under the member's own questions. No other messages, polls, deals or replies. Reactions and poll votes are open to every member, and editing or deleting your own message is never blocked by a later policy change.
- Residents opens when the stage is Ready to move or Occupied, or when a moderator ticks "Residents topic" on the project. Until then it is hidden and can't be posted in.
- The old `/p/{slug}/t/general` link redirects to Owners, because a link can't tell which half it meant.

**The Board: petitions only.** A list, not a chat: no composer, only signing. It sits at the top of a project's Discuss tab, showing open petitions (nearest deadline first) and then recently closed ones with their outcome. Polls stay in the chats.
- **Starting one:** from a topic chat, by a role the policy allows (by default, existing buyers). The organiser gives a title, the demand, who it's addressed to (for example the builder, the society or MahaRERA), an optional closing date, and **who may sign**, chosen from the roles the policy allows (by default existing buyers, tenants / residents and prospective buyers). Builder reps, brokers and bank / finance never sign. The card reads "Open to: owners of flats".
- **Discussion:** creating a petition posts a card in that topic chat; replies there quote it. The petition links to that discussion ("12 replies in Construction and handover"), so there's no thread per petition.
- **Signing needs a real name.** The signing sheet asks for a full name (pre-filled from the display name) and a tick: "This is my real name. Members of this project will see it with the petition." The name is stored on the signature, so a later display-name change doesn't alter it. A second tick, off by default, lets the signer include their flat number in the organiser's export. A signer can withdraw while the petition is open.
- **Who sees what:** members of the project see signers' names with tower and floor band. Everyone else sees counts only: "48 signed · 35 owners covering 31 flats". A flat counts once however many co-owners sign. The flat number never appears on a page.
- **Export:** the organiser downloads the signature list (name, role, tower, floor band, and flat number only for signers who allowed it) to send.
- **Lifecycle:** draft → open → closed, with an outcome ("Sent to builder on 2 Dec", "Builder replied", "Filed with MahaRERA"). Only the organiser posts short status updates on the petition. Moderators can close or remove one that breaks the rules.
- **Weight without ID checks (for now):** Google sign-in proves only an account; phone sign-in and claim verification (both later) make signatures stronger. The flats-covered count is the main guard against padding.

## 4. Domain model

### 4.1 Tables (Postgres)

```
users            id, firebase_uid (unique), display_name (editable, defaults to the Google name), handle (unique, internal), avatar_url, created_at, is_moderator
localities       id, name, city, slug (unique)

places           id, kind ('project' | 'property'),
                 canonical_key (unique),              -- see section 5
                 public_slug (unique),                -- never contains a flat number
                 name, parent_id → places, locality_id,
                 rera_id (unique, nullable),
                 tower, floor, unit_no_private,       -- unit_no_private is never rendered
                 config, status, possession_date,
                 source ('rera' | 'user'), verified, created_by, created_at,
                 merged_into_id → places (nullable) -- set when merged away
                 is_published (default true; a claimed home page starts false), published_by, published_at

place_facts     place_id, group, key, value, source, as_of     -- grouped details
project_registrations place_id, rera_id (unique), registered_name, promoter, pincode, source_url, sort   -- one per MahaRERA phase
place_photos    place_id, url, caption, sort, source, added_by
builders        id, name, slug (unique), canonical_key (unique), merged_into_id
project_builders place_id, builder_id, sort (0 = lead), role ('JV partner', ...)   PK(place_id, builder_id)
place_aliases   slug (unique) → place_id           -- old slugs redirect after merges/renames
project_units   id, project_id → places, tower, unit_no_private, floor, config,
                 canonical_key (unique, the flat key of section 5), home_place_id → places (nullable, set on first claim)
unit_claims     unit_id, user_id, created_at, status ('accepted' | 'pending' | 'declined'), decided_by, decided_at
                 PK(unit_id, user_id)   -- co-owners; never public
home_notes      id, place_id, user_id, body, created_at, edited_at      -- claimants only
home_photos     id, place_id, url, caption, added_by, created_at        -- claimants only

memberships      user_id, place_id, role, created_at        PK(user_id, place_id)
                 role ∈ buyer (existing buyer) | prospect | tenant (tenant / resident) | builder_rep | finance | broker
                 (M2 migration: owner → buyer, resident → tenant, visitor → prospect)

place_officials place_id, user_id, kind ('owner' | 'builder'),
                 status ('pending' | 'verified' | 'revoked'),
                 evidence_ref, verified_by, verified_at      -- section 4.4

threads          id, place_id, key, title, sort             UNIQUE(place_id, key)
posts            id, thread_id, place_id, user_id, parent_id,
                 kind ('comment' | 'review' | 'question' | 'update' | 'deal'),
                 body, rating (1..5, reviews only), created_at, edited_at, deleted_at
                 UNIQUE(place_id, user_id) WHERE kind = 'review' AND parent_id IS NULL
reactions        post_id, user_id, type ('helpful' | 'join')  PK(post_id, user_id, type)

topic_policies   project_id (nullable: null = global), topic_key, role, permission ('post' | 'ask' | 'read')
                 UNIQUE(project_id, topic_key, role)   -- topic_key also covers 'petition.start' and 'petition.sign'
petitions        id, place_id, thread_id (where its card is posted), post_id (the card), organiser_id,
                 title, body, addressed_to, closes_at, allowed_roles, status ('draft' | 'open' | 'closed' | 'removed'),
                 outcome, created_at, closed_at
petition_signatures petition_id, user_id, signed_name, role (at signing), unit_id (nullable, from an accepted claim),
                 include_flat_no, created_at, withdrawn_at        PK(petition_id, user_id)
petition_updates id, petition_id, body, created_at                -- organiser only

reports          id, reporter_id, kind ('duplicate' | 'abuse' | 'wrong_info'),
                 place_id, other_place_id (duplicates), post_id (abuse), note,
                 status ('open' | 'merged' | 'rejected'), handled_by, handled_at
merges           id, from_place_id, into_place_id, moderator_id, at, summary_json
```

### 4.2 Roles vs officials

- **Membership role:** self-declared, one per user per page. It drives the badge on every post ("Tenant", "Booked buyer").
- **Official:** a verified relationship that we grant (see section 4.4). It sits on top of the membership role.

### 4.3 Privacy of flat numbers

- `unit_no_private` is stored so the duplicate check works, but it's never rendered, returned by the API, or put in a URL.
- Pages show the tower, a floor band (exact floor by default, or "floors 10–14" for small buildings; open question Q5), and the configuration.
- Typing the exact flat number in "Add a place" or search finds the right page, but the result is shown without the number.
- Public slugs use an opaque suffix, for example `/p/riverstone-heights-kharadi-c-f12-3-bhk-k7q2`. Every page lives under `/p/{slug}`.

### 4.4 Verified officials (designed now, built later)

- A property's **verified owner** and a project's **builder representative** both use the same mechanism: `place_officials`.
- **Builder officials (decided 2026-11-30, built later):** a representative is verified once for the builder, and their "Builder official" badge then applies on all of that builder's projects (`builder_officials`), rather than project by project.
- **How it looks:** their posts get a distinct badge, and their replies are visually set apart. The page header shows "Owner responds here" or "Builder responds here".
- **What they can't do:** delete, hide, reorder, or pin other people's posts. They get no extra moderation power.
- **Notifications:** they're notified of new questions on their page.
- **Verification (later):** for owners, a document (sale agreement or tax bill) reviewed by a moderator. For builders, an email on the builder's domain plus a manual check.
- **MVP work:** create the table and the badge rendering; leave the verification flow out.

## 5. Identity and duplicate prevention

Every create goes through `CanonicalKey(input)`, and `places.canonical_key` is unique. If a create collides on that key, it returns the existing page instead of making a new one.

| Kind | Key |
|---|---|
| RERA project | `rera:{normalised RERA number}` |
| Other project | `proj:{city}:{locality}:{normalised name}` |
| Flat | `unit:{projectId}:{normalised tower}:{normalised flat number}` |
| Independent house (later) | `addr:{city}:{locality}:{normalised address}`, later a map pin or survey number |

**Normalisation rules**
- Names: lowercase; strip punctuation and filler words ("the", "apartments", "CHS", "residency"); turn "&" into "and".
- Towers: "Tower A", "Wing-A", "A wing", and "Bldg A" all become `a`.
- Flat numbers: "Flat 1203", "C-1203", and "#1203" with tower C all become `1203`.

**Fuzzy "did you mean":** Postgres `pg_trgm` similarity on the name, filtered to the same locality, runs live while the user types. A match of 0.5 or more is shown before the user can continue.

**When a duplicate slips through:** any user can report it, and a moderator merges the two. The merge runs in one transaction:
1. Re-point the from-page's posts, memberships, and reactions to the surviving page. For reviews, if a user has one on both pages, keep the newer and archive the other.
2. Merge the threads by key.
3. Set `merged_into_id` on the old page.
4. Add the old slug to `place_aliases`, so links already shared on WhatsApp redirect with a 301.
5. Write a `merges` row so the merge can be audited and undone by hand.

## 6. Architecture (.NET 11)

```
HouseChat.sln
├─ src/HouseChat.Domain      entities, canonical-key rules, policies (no dependencies)
├─ src/HouseChat.Data        EF Core 11 + Npgsql, migrations, pg_trgm queries
├─ src/HouseChat.Ui          Razor Class Library: all pages/components, shared web+MAUI
├─ src/HouseChat.Web         ASP.NET Core host: Blazor Web App, minimal API, SignalR hub, auth
├─ src/HouseChat.Ingest      worker: MahaRERA import / refresh (scheduled)
├─ src/HouseChat.App         .NET MAUI Blazor Hybrid shell (later; reuses HouseChat.Ui)
└─ tests/                    xUnit: canonical keys, merge, privacy (flat no. never serialised)
```

### 6.1 Rendering

| Surface | Blazor render mode | Why |
|---|---|---|
| Feed, project and property pages | Static server rendering, with streaming | Fast first load and SEO: people google "<society> reviews" |
| Composer, reactions, live new posts | Interactive Server, on just those components | Live updates over the SignalR circuit with no client download |
| MAUI app (later) | Blazor Hybrid using the same `HouseChat.Ui` components | One UI codebase |

**Rule for shared components:** components in `HouseChat.Ui` depend only on interfaces such as `IFeedService`, `IDiscussionService`, and `IPlaceService`.
- The web host implements them against EF Core directly.
- MAUI implements them over HTTP against the minimal API in `HouseChat.Web`.
- This is what keeps MAUI possible later without a rewrite.

### 6.2 Auth: Firebase Authentication (Google sign-in now, phone later)

Firebase is only the identity provider. Sessions and users stay in our own app and database.

**Web sign-in flow**
1. The sign-in page loads the Firebase JS SDK through a small JS interop module and shows "Sign in with Google".
2. The browser gets a Firebase ID token and POSTs it to `/auth/session`.
3. The server verifies the token with the `FirebaseAdmin` .NET SDK.
4. The server finds or creates the local `users` row (keyed by `firebase_uid`) and issues an ASP.NET Core auth cookie.
5. From then on, Blazor only ever sees our cookie, never the Firebase token.

**MAUI (later):** native Google or Firebase sign-in, then the same token exchange, which returns a bearer token.

**Phone sign-in:** Firebase phone auth, switched on later with no new design work.
- Firebase sends the SMS itself from Google's sender, so we don't do DLT registration (this matches the VeganAdda experience). The trade-off is that we can't use our own sender ID.
- Cost: India is $0.07 per SMS after the first 10 per day, and every send is billed, even codes nobody enters.
- Guardrails when it's switched on:
  - SMS region policy set to allow India only.
  - App Check / reCAPTCHA turned on.
  - A daily budget alert.
  - Google stays the default option.
- Firebase's SIM-based Phone Number Verification (no SMS) went GA in 2026, but its supported-carrier list doesn't include India yet. Revisit later.

**Cost of Google sign-in:** free on the Firebase Auth tier.

**Development:** a dev-only login picker, compiled out of Release builds.

**Storage:** we keep `firebase_uid`, display name, and avatar. Email and phone stay with Firebase unless we need them later.

### 6.3 Realtime

- One SignalR group per page.
- New posts and reactions are pushed to viewers of that page.
- The web app gets this over the Interactive Server circuit; MAUI connects to the hub directly.

## 7. Data sourcing

1. **MahaRERA (primary, projects):**
   - Data: project name, promoter, RERA number, location, towers, units, proposed and revised completion dates, quarterly progress.
   - The import worker upserts by RERA number. It only ever writes `place_facts` with `source='rera'`, and never touches discussion.
   - **Terms (checked 2026-11-29):**
     - MahaRERA's copyright policy allows reproducing portal material free of charge without specific permission. The conditions: reproduce it accurately, don't use it in a derogatory or misleading context, and acknowledge the source prominently.
     - The Terms & Conditions say nothing about automated access.
     - `robots.txt` returned 403, so it couldn't be read.
     - The project search list (about 49.5k registered projects) is public, with no login.
   - **Ingest rules that follow from this:**
     - Only fetch the launch districts (Pune).
     - At most 1 request every few seconds, off-peak, with responses cached.
     - Store the source URL and fetch date with every fact.
     - Show "Source: MahaRERA" on every page that uses the data.
     - Never edit RERA facts. User corrections live beside them, labelled as user-added.
     - If a CAPTCHA, login, or block appears, the job stops. It never tries to get around one.
   - **Optional:** email MahaRERA describing the use, to get written confirmation before scaling past Pune.
   - **Fallback:** curate the few hundred launch projects by hand from the same public pages.
   - **Found 2026-11-30:** the search list (`maharera.maharashtra.gov.in/projects-search-result`, searchable by pincode) is public: RERA number, name, promoter, taluka, pincode, last-modified date. Each project's detail page (`maharerait.maharashtra.gov.in/public/project/view/{id}`: dates, % built, type, address) is behind a CAPTCHA, so the ingest cannot read it. The list's completion filters only work through the form (POST), not the URL.
   - **Launch data (decided 2026-11-30):** list-only: registered name, RERA number, promoter, pincode and a "View on MahaRERA" link; stage and dates stay empty rather than guessed. Getting dates needs either MahaRERA's agreement (email) or a person passing the CAPTCHA while we read.
   - **Real data is not source code (decided 2026-11-30).** Moderators enter places in the console (`/admin`) or import a JSON file there / through `POST /api/admin/import`; it lives only in the database. The first collection (6 Kharadi projects, Upper Kharadi, Gera's Planet of Joy with its 4 phases) is in `local-data/kharadi-rera.json`, which git ignores. Lodha Giardino and Lodha Estilo weren't found under those names in MahaRERA's Pune list; they're added without a RERA number until a moderator links it.
2. **OpenStreetMap:** locality boundaries and project pins (ODbL, with attribution).
3. **Users:** flats, plus corrections through "wrong info" reports.
4. **Not used:** 99acres, MagicBricks, and other portals. Their terms forbid scraping, they block bots, and their data is the duplicated mess we're replacing.

**Seed format.** One JSON format serves the made-up development sample (`seed/sample-pune.json`, loaded on start-up in Development only, with a "Sample data" banner) and the console's import of real data. Both are safe to re-run: existing rows are left alone. A real-data file holds localities, projects, phases (`registrations`) and facts only, never people or posts; each registry fact has `source: Rera` and the MahaRERA link it came from.

**Moderator console** (`/admin`, moderators only):
- Projects: create and edit; RERA registrations (one per phase) with **Look up on MahaRERA**, which reads the public search list (no CAPTCHA; one request per 3 s, cached a day) and pre-fills the registered name, promoter, pincode and link; builders lead first with roles; facts with their source; photos (JPEG/PNG, 5 MB, location metadata removed, stored on a server volume and served at `/media`).
- The same identity rules as everywhere: an existing canonical key or a RERA number already on another page is refused with a link to that page; similar names in the same locality are flagged.
- Localities (the city picker is built from them), builders (rename), featured order, JSON import.
- API for scripts, same cookie and policy: `POST /api/admin/import`, `GET /api/admin/rera/{reraId}`.

**Hook for first users:** "Every MahaRERA project in Kharadi, Wagholi, and Hinjewadi already has a page. Find yours and track possession, progress, and delays in one place, with other buyers."
- Seed each launch project with its RERA facts, so no page is ever empty.
- Distribute links in existing buyer WhatsApp groups.

## 8. Hosting (your VPS)

```
docker compose:
  caddy      :443, automatic TLS, reverse proxy, static file caching
  web        HouseChat.Web (ASP.NET Core, Kestrel)
  ingest     HouseChat.Ingest (scheduled)
  postgres   16+, with pg_trgm; volume on local disk
```

- **Backups:** nightly `pg_dump`, encrypted and copied off the server (R2 or Backblaze B2), keeping 14 daily and 8 weekly copies. Run a restore drill once a month.
- **Media:** covers go to R2 or B2 object storage, not the VPS disk.
- **Operations:** an uptime check, unattended security upgrades, and logs shipped off the box.
- **Sizing:** 2 vCPU and 4 GB RAM is comfortable; 2 GB works if Postgres is tuned down.
- **Legal:** a grievance-officer contact page and email, as required for intermediaries under India's IT Rules 2021. It's just a page, not a feature.

## 9. Milestones

| # | Outcome |
|---|---|
| M0 | Solution skeleton, Docker Compose, CI, Postgres migrations, canonical-key library with tests |
| M1 | Read-only site: feed, search, project and property pages from seeded data. Built with a made-up development sample (`src/HouseChat.Web/seed/sample-pune.json`); the real hand-curated Kharadi file uses the same seed format |
| M2 | Google sign-in (Firebase), editable display name, join with role, unit list and private home pages (section 3.4), post, reply, helpful reactions, reviews, group deals, polls, member photos, live updates |
| M2.5 | Topics split (Owners, House hunters, Residents), the posting policy and its console grid, the Board and petitions (section 3.5) |
| M3 | Add a place with live duplicate check; flats under projects; privacy rules enforced and tested |
| M4 | Reports, moderator queue, merge with redirects |
| M5 | MahaRERA ingest for the launch micro-markets, PWA install, deploy to VPS, soft launch |
| Later | Verified officials, MAUI app, old societies (OSM), independent houses, photos, monetisation |

## 10. Decisions log

| Topic | Decision |
|---|---|
| Threads | Hybrid: fixed topics for projects, single thread for properties |
| Topics | General split into Owners and House hunters; Residents added once possession starts |
| Posting policy | Everyone reads everything; who posts where is a topic × role grid moderators edit at any time; per-project overrides later |
| Petitions | A Board of petitions only (no chat, no polls); organiser picks who may sign; real names, seen by members; the public sees counts |
| Photos | Carousel on every project and home page; photos allowed in chat messages and reviews |
| Data entry | Real places are entered through the moderator console or its import, never committed as code |
| Phases | One page per society; each MahaRERA registration (phase) is linked to it (`project_registrations`, RERA number UNIQUE) |
| Moderators | Google sign-in through Firebase; moderators are the Google accounts listed in the server's settings |
| Upper Kharadi | Its own locality next to Kharadi |
| Discussion layout | Chat-first: full-screen topic chats with quoted replies; reviews stay as cards; three columns on desktop |
| Offers / brokers | Not in MVP. Chat is the USP. |
| Builder accounts | Only once there are enough users; verified once per builder, badge on all its projects (later) |
| Builders | First-class: `builders` + ordered `project_builders` (lead first, optional role); same duplicate rules as places; builder page without its own discussion for now (a builder thread comes later) |
| Home page | City picker (Pune; more cities coming soon) and a moderator-ordered featured carousel |
| Verified owners | Same mechanism as builders; built later |
| Join roles | Existing buyer, prospective buyer, tenant / resident, builder rep, bank / finance, broker; self-declared, plain badge |
| Units | Moderators list each project's towers and flats; an existing buyer picks theirs; the home page is created private on first claim and claimants publish it |
| Names | Google name by default, editable (phone sign-in comes later); not unique |
| Duplicates | Anyone reports, moderator merges, old links redirect |
| Old societies | Seeded later; launch with under-construction projects |
| Moderation weighting / takedown flow | Not at day one |
| Monetisation | After traction |
| Flat numbers | Never public |
| Stack | .NET 11 (moved up from .NET 10 on 2026-11-29): Blazor Web App now, MAUI Blazor Hybrid later, Postgres |
| Hosting | Your own VPS with Docker Compose |
| Sign-in | Firebase Auth: Google now, phone OTP later (no DLT; $0.07/SMS) |
| RERA data | Reuse allowed with prominent attribution; polite, district-scoped ingest |

## 11. Open questions

1. **Resolved: MahaRERA.** Reuse is allowed with attribution; ingest politely (section 7).
2. **Resolved: sign-in.** Firebase Auth with Google sign-in for the MVP; Firebase phone auth later (section 6.2).
3. **Photos:** decided. Every project and home page has a swipeable photo carousel (`place_photos`), and chat messages and reviews can carry photos (`post_photos`, shown as a grid in the bubble). Development uses sample illustrations from `tools/make-sample-photos.py`. Decided for M2: members add up to 4 photos per message (5 MB each); page carousel photos stay moderator-only. Still open: moderation of photos.
4. **Moderators:** who are they at launch (you, plus trusted early users)?
5. **Floor privacy:** in small buildings with few flats per floor, tower plus floor may still identify the flat. Should we show a floor band there?
6. **Resolved: names.** The Google name by default, which members can edit (section 3.2, Profile).
