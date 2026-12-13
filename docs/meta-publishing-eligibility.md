# Meta publishing eligibility

## Purpose and scope

Phase G1 of the master spec asks whether Penguin Plank can publish to its own Facebook Page and Instagram professional account through Meta's APIs. This document holds the confirmed documentation findings, the results of a read-only eligibility check run by the Owner against the Owner's own accounts, and a written go/no-go decision. It builds no publishing capability and publishes nothing.

- The Social Content Planner and its manual export path are unchanged by this work.
- This document does not edit `Steering/Penguin-Plank-Kiro-Spec.md`. Checking G1 is a separate Owner decision. The Owner has authorized it, and the master spec update is made in the same pull request with this document as evidence (see Sign-off).
- The Owner's decision of 2026-12-13 is Go with conditions for both platforms. It covers technical feasibility and continued design work only, and does not authorize production publishing, Live mode, test posts, uploads or scheduling against Meta.
- This document contains no Secret. Tokens are described only by type, permissions, expiry and, at most, the last four characters.

## Documentation findings

Each answer carries a Source_Citation (Meta for Developers URL and the date it was read). Evidence is `Docs`, `Check` or `Both`. Status is `Confirmed`, `Unresolved` or `Conflict`. For `Unresolved`, the Resolution names the check step or later phase that resolves it. For `Conflict`, the Resolution records both results and which one the Decision record relies on.

### Facebook Page publishing

| Question | Answer | Source | Evidence | Status | Resolution |
|---|---|---|---|---|---|
| Supported content types | Text and link posts through the Page feed endpoint, photo posts through the Page photos endpoint, video posts through the separate Video API, and Reels through the Page video_reels endpoint. Reels can be published only to Facebook Pages. | https://developers.facebook.com/docs/pages-api/posts ; https://developers.facebook.com/docs/video-api/guides/reels-publishing (read 2026-12-13) | Docs | Confirmed | None. The check does not publish, so these are not exercised against the Owner's Page. |
| Scheduling support | Supported. A feed post is created with published=false plus scheduled_publish_time, and the time must be between 10 minutes and 30 days after the request. The photos endpoint also lists published and scheduled_publish_time (Pages only). Reels use video_state SCHEDULED with a time more than 10 minutes and within 29 days ahead. Meta recommends the app enforce the Reels publishing limit itself when it lets users schedule. | https://developers.facebook.com/docs/pages-api/posts ; https://developers.facebook.com/docs/graph-api/reference/page/photos/ ; https://developers.facebook.com/docs/video-api/guides/reels-publishing (read 2026-12-13) | Docs | Confirmed | None. Scheduling is not exercised because it creates content. |
| Required permissions | For Page posts the guide lists pages_manage_posts, pages_manage_engagement, pages_read_engagement and pages_read_user_engagement, plus publish_video for video. The Reels guide lists pages_show_list, pages_read_engagement and pages_manage_posts. The user must be able to perform the CREATE_CONTENT, MANAGE and MODERATE tasks on the Page, and a Page admin can perform all tasks. | https://developers.facebook.com/docs/pages-api/posts ; https://developers.facebook.com/docs/video-api/guides/reels-publishing ; https://developers.facebook.com/documentation/pages-api/overview (read 2026-12-13) | Both | Confirmed | Run 2026-12-13 step 2: the Reels set (`pages_show_list`, `pages_read_engagement`, `pages_manage_posts`) is granted to a development-mode app without App Review. `pages_manage_engagement`, `pages_read_user_engagement` and `publish_video` were not requested, so the check neither confirms nor refutes them. The task requirement (CREATE_CONTENT, MANAGE, MODERATE on the Page) was not observed through the API; see the open item on the empty `me/accounts` result. |
| Account type and linkage prerequisites | A Page access token is required, obtained by exchanging a user access token for a Page token. The user must own the Page or hold a Page task that permits the action. No Business Manager link or Instagram link is stated as a prerequisite for Facebook Page posting. | https://developers.facebook.com/documentation/pages-api/overview ; https://developers.facebook.com/documentation/facebook-login/guides/access-tokens (read 2026-12-13) | Both | Unresolved | Run 2026-12-13 step 3: the Page is reachable by direct lookup with a USER token, but `me/accounts` returned no data, so the documented route of exchanging a user token for a Page token through that list was not observed and the tasks the token carries were not read. Business Suite shows the Owner has full Page access. The cause is not confirmed. Resolve through the follow-up checks in the open item "Empty `me/accounts` result" below before G3 relies on a Page token. |
| Image format | The pages posts guide and the Page photos reference do not state accepted image file formats. | https://developers.facebook.com/docs/pages-api/posts ; https://developers.facebook.com/docs/graph-api/reference/page/photos/ (read 2026-12-13) | Docs | Unresolved | Not stated on the pages read. Resolve in G2 design from the Photo reference or by a controlled test upload in G3, and record the result then. |
| Image size | No maximum file size or pixel dimensions for Page photos are stated on the pages read. | https://developers.facebook.com/docs/pages-api/posts ; https://developers.facebook.com/docs/graph-api/reference/page/photos/ (read 2026-12-13) | Docs | Unresolved | Same as image format. Resolve in G2 design or G3 before approved-media preparation is built. |
| Image count limit | No limit on photos per Page post is stated on the pages read. Third-party sources describe uploading photos unpublished and attaching them to a feed post, but the official pages read do not confirm it, so it is not relied on. | https://developers.facebook.com/docs/pages-api/posts ; https://developers.facebook.com/docs/graph-api/reference/page/photos/ (read 2026-12-13) | Docs | Unresolved | Confirm against the Page Feed reference or a later Meta page before G3 plans multi-photo Facebook posts. The manual path remains available. |
| Public image URL requirement | The photos endpoint accepts either a url parameter pointing to a photo already on the internet or a file attachment, so an upload without a public URL appears possible for Page photos. Meta's fetch conditions for a url value (authentication, robots rules) are not stated on that page. For Reels, a hosted file must be fetchable by Meta's crawler and URLs needing authentication are not supported, but a local file upload is also supported. | https://developers.facebook.com/docs/graph-api/reference/page/photos/ ; https://developers.facebook.com/docs/video-api/guides/reels-publishing (read 2026-12-13) | Docs | Confirmed | Effect on G2 (private file store versus time-limited URL) is decided in the Decision record. Fetch conditions for the photo url parameter stay open for G3. |
| Rate limits | Pages API calls made with a Page or system user token fall under business-use-case limits of 4800 times the number of engaged users in a rolling 24 hours. Calls with a user or app token fall under platform limits. Reels publishing is capped at 30 API-published posts in a 24-hour moving period. The Owner's real quota depends on Page engagement and is not stated for this Page. | https://developers.facebook.com/docs/graph-api/overview/rate-limiting ; https://developers.facebook.com/docs/video-api/guides/reels-publishing (read 2026-12-13) | Docs | Confirmed | The check may show the usage header on responses once enough calls are made. The quota for a small Page can be observed in a later phase. |
| Token types | Page access token (per Page, admin and app), user access token (needed to obtain a Page token), and system user access token (programmatic, no user re-authentication, generated in Business settings). | https://developers.facebook.com/documentation/facebook-login/guides/access-tokens (read 2026-12-13) | Both | Confirmed | Run 2026-12-13 step 1: the token inspected was a USER token. A Page access token was not obtained because `me/accounts` returned no data, so the Page token path is documented but not observed. Step 7 (long-lived exchange) was deferred. |
| Token expiry and renewal | Short-lived user tokens last about one to two hours and long-lived user tokens about 60 days. A long-lived Page token generated from a long-lived user token has no expiry date and is invalidated only under certain conditions. Exchanging a token needs the app secret and a server-side call, and an expired token cannot be exchanged. System user tokens let the creator choose an expiration preference. Meta says these lifetimes may change without warning. | https://developers.facebook.com/documentation/facebook-login/guides/access-tokens ; https://developers.facebook.com/documentation/facebook-login/guides/access-tokens/get-long-lived (read 2026-12-13) | Docs | Confirmed | Check step 7 records whether a longer-lived token can be obtained. The invalidation conditions are in a separate Meta page not read here. |
| App review or business verification for own accounts | App Review is not required if the app is used only by people with a role on the app. Business and Consumer apps get Standard Access automatically, and Standard Access permissions can be requested from role users. Advanced Access, needed for users without a role, requires Business Verification and App Review. For the Owner's own Page, with the Owner as app admin, Standard Access is expected to suffice. | https://developers.facebook.com/docs/app-review ; https://developers.facebook.com/docs/graph-api/overview/access-levels ; https://developers.facebook.com/documentation/pages-api/overview (read 2026-12-13) | Both | Confirmed | Run 2026-12-13 steps 1 and 2: `pages_show_list`, `pages_read_engagement` and `pages_manage_posts` were granted to a development-mode app with the Owner as administrator, without App Review. Permissions not requested in the run are not covered. |
| Development-mode publishing to own accounts without app review, and any limit in that mode | A development-mode app can request permissions with Standard or Advanced access from role users only, so the Owner as a role user can grant them without App Review. Meta does not state a publishing quota specific to development mode on the pages read. Meta also states that data generated in development mode, such as test posts, is visible only to role users until the app goes live. Whether a development-mode post on the Page is publicly visible to followers is not stated. | https://developers.facebook.com/docs/development/build-and-test/app-modes ; https://developers.facebook.com/documentation/pages-api/overview (read 2026-12-13) | Both | Unresolved | Run 2026-12-13 confirmed the permission half: the Page permissions were granted to a development-mode app for a role user without review. Visibility of development-mode Page posts to the public is unresolved. A read-only check cannot test it because it requires publishing. Record as an open question for G2 and G3, where the Owner would decide whether switching the app to Live mode is acceptable. |
| Carousel and Reel support, with media constraints | Reels are supported for Pages. Video constraints: 9x16 aspect ratio, .mp4 recommended, 1080x1920 recommended and 540x960 minimum, 24 to 60 frames per second, 3 to 90 seconds (60 seconds at most for a Reel shared as a Page story), H.264 or H.265 video and AAC audio. Reels need a three-step upload (start, upload, finish) and the pages_manage_posts permission. A multi-photo Facebook carousel is not documented on the pages read. | https://developers.facebook.com/docs/video-api/guides/reels-publishing ; https://developers.facebook.com/docs/pages-api/posts (read 2026-12-13) | Docs | Unresolved | Reel constraints are Confirmed. Facebook carousel or multi-photo support is not stated on the pages read, so the row stays Unresolved. Resolve it in G2 design before G3 lists Facebook carousels. R15 lists carousels as an Instagram target, so this does not block Facebook photo posts. |

### Instagram Content Publishing

Instagram access route assumed by the Decision record: Instagram API with Facebook Login (Page-linked), provisionally. Meta documents three setups for content publishing, all supported: Instagram API with Facebook Login (graph.facebook.com, Page required, `instagram_*` permissions), Instagram API with Instagram Login (graph.instagram.com, no Page required, `instagram_business_*` permissions) and Instagram API with Unified Login (recommended by Meta for new integrations, needs a business portfolio and a system user token). Reasons for the provisional choice: the Owner's Instagram account is linked to the Owner's Facebook Page, Facebook Page publishing needs Page access anyway so one Meta_Dev_App and one login can serve both platforms, and the read-only check (steps 3 to 5) reads the Page-to-Instagram link, which only exists on this route. Instagram Login stays a candidate because it needs no Page link and its long-lived tokens are refreshable. The final route is chosen in the Decision record after the check. Unified Login is not evaluated further here. The route changes the permission names, host, token type and token renewal, so rows below name the route where it matters. Sources: https://developers.facebook.com/docs/instagram-platform/overview ; https://developers.facebook.com/docs/instagram-platform/content-publishing (read 2026-12-13).

| Question | Answer | Source | Evidence | Status | Resolution |
|---|---|---|---|---|---|
| Supported content types | Single images, single videos, Reels, Stories and carousels (multiple images and videos in one post) on Instagram professional accounts. The flow is create a container, upload the media, then publish the container. Reels and Stories use a video container, and trial Reels exist. Shopping tags and filters are not supported. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (read 2026-12-13) | Docs | Confirmed | None. The check does not create containers, so no type is exercised against the Owner's account. |
| Scheduling support | No native schedule parameter appears on the content publishing guide or the media and media_publish references. The guide advises apps that let users schedule posts to enforce the publishing limit themselves, which implies scheduling is done by the app (create the container and publish at the chosen time). Containers expire after 24 hours, so an app-side scheduler would need to create the container close to the slot. A 2021 Meta blog post says the API supports scheduling and publishing, but its other details (25 posts per day, App Review required) are outdated, so it is not relied on. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media ; https://developers.facebook.com/blog/post/2021/01/26/introducing-instagram-content-publishing-api/ (read 2026-12-13) | Docs | Unresolved | Whether Meta offers server-side scheduling is not stated on the current reference pages. Resolve in G2 design by assuming app-side scheduling (container created shortly before the slot) and confirm in G3. The read-only check cannot test it. |
| Required permissions | Facebook Login route: `instagram_basic`, `instagram_content_publish` and `pages_read_engagement`, plus `ads_management` or `ads_read` if the user holds the Page role through Business Manager. Instagram Login route: `instagram_business_basic` and `instagram_business_content_publish`. On the Facebook Login route the user must be able to perform the MANAGE or CREATE_CONTENT task on the linked Page. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media_publish ; https://developers.facebook.com/docs/instagram-platform/overview (read 2026-12-13) | Both | Confirmed | Run 2026-12-13 steps 1 and 2: `instagram_basic`, `instagram_content_publish` and `pages_read_engagement` are all granted without App Review. `ads_management` and `ads_read` were not requested. Meta lists them as needed when the user holds the Page role through Business Manager, and the Page is managed through a business portfolio, so whether they are needed is not settled by this run. |
| Account type and linkage prerequisites | The Instagram account must be a professional account (Business or Creator). Facebook Login route: the account must be connected to a Facebook Page and the user must be able to do admin-equivalent tasks on it. Instagram Login route: no Page link is required. If the linked Page requires Page Publishing Authorization, publishing fails until it is completed. If the Page requires two-factor authentication, the user must have completed it. A Page can start requiring authorization later and Meta cannot be asked in advance, so Meta advises completing it early. | https://developers.facebook.com/docs/instagram-platform/overview ; https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (read 2026-12-13) | Both | Confirmed | Run 2026-12-13 steps 4 and 5: the Page's `instagram_business_account` field returned an account, and a direct lookup of that account succeeded with the USER token, so the account is professional, linked to the Page and reachable. Business versus Creator was not verified. Whether the Page requires Page Publishing Authorization is not visible to a read-only check, so it stays an Owner prerequisite to confirm in the Page settings. |
| Image format | JPEG only. Extended JPEG variants such as MPO and JPS are not supported. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (read 2026-12-13) | Docs | Confirmed | None. Approved-media preparation in G2 must produce standard JPEG for Instagram. |
| Image size | Maximum file size 8 MB. Aspect ratio must be between 4:5 and 1.91:1. Width from 320 pixels (scaled up if smaller) to 1440 pixels (scaled down if larger). Images are converted to sRGB. | https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (read 2026-12-13) | Docs | Confirmed | None. |
| Image count limit | A single image post carries one image. A carousel holds up to 20 images, videos or a mix, so the figure of 10 that is often quoted is not what the current Meta pages say. The guide and the media reference agree on 20. Carousel children cannot carry their own captions, and images are cropped to the first item's aspect ratio (default 1:1). | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (read 2026-12-13) | Docs | Confirmed | None. Re-read the limit in G3 before building carousels, because the figure may change. |
| Public image URL requirement | Required for images. Meta fetches the image_url value, so the file must be on a publicly accessible server at the time of the publish attempt. There is no local image upload. A resumable upload exists for videos only, from a local file or a public file URL. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (read 2026-12-13) | Docs | Confirmed | Effect on G2 (time-limited public URL and the private file store) is decided in the Decision record. |
| Rate limits | The main limit differs between Meta pages. The content publishing guide says 100 API-published posts in a rolling 24 hours, while the same guide's carousel section, the media_publish reference and the content_publishing_limit reference say 50 (that endpoint reports quota_total as 50 over 86400 seconds). A carousel counts as one post. In addition, an account can create 400 containers per rolling 24 hours, and all endpoints fall under business-use-case call limits of 4800 times the account's impressions in 24 hours. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media_publish ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/content_publishing_limit ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media ; https://developers.facebook.com/docs/instagram-platform/overview (read 2026-12-13) | Both | Confirmed | Conflict resolved for this account only. Meta's pages disagree: 100 (guide) and 50 (three other Meta pages). Run 2026-12-13 step 6 read the content_publishing_limit endpoint and the live value was `quota_total` 100 over 86400 seconds, with `quota_usage` 0, which matches the guide and not the other three pages. Those pages still say 50, so Meta's documentation remains inconsistent and the live value could change. The Decision record relies on the observed 100 for this account and requires the application to read `content_publishing_limit` at run time instead of hard-coding either figure. The 400 containers and 4800 call limits were not observed. |
| Token types | Facebook Login route: the guide's requirements table names a Facebook Page access token, while the media, media_publish and content_publishing_limit references name a Facebook User access token. Instagram Login route: an Instagram User access token. Unified Login: a Business Integration System User access token. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media_publish ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/content_publishing_limit (read 2026-12-13) | Both | Conflict | Meta's pages disagree on user versus Page token for the Facebook Login route. The Decision record relies on the Facebook User access token, which has a stated 60-day lifetime, as the cautious assumption. Run 2026-12-13 step 1: the token was a USER token, and it was accepted for the read-only calls to the Instagram account and to `content_publishing_limit`, which the references say take a User token. That supports the assumption for reads only. Whether a Page token is accepted for Instagram publishing is settled only by a real publish, so resolve it in G2 design or G3. |
| Token expiry and renewal | Authorization codes and short-lived tokens last one hour. A long-lived token lasts 60 days. Instagram Login route: a long-lived Instagram token can be refreshed for another 60 days if it is valid, at least 24 hours old and the account granted `instagram_business_basic`. A token not refreshed within 60 days expires and cannot be refreshed. The exchange needs the app secret, so it must run server-side. Facebook Login route: long-lived user tokens also last 60 days (see the Facebook table for the Page token details). Meta says lifetimes may change. | https://developers.facebook.com/docs/instagram-platform/overview ; https://developers.facebook.com/docs/instagram-platform/instagram-api-with-instagram-login/business-login ; https://developers.facebook.com/documentation/facebook-login/guides/access-tokens (read 2026-12-13) | Docs | Confirmed | Check step 7 records whether a longer-lived token can be obtained. The Owner action when a token expires goes in the Decision record. |
| App review or business verification for own accounts | Standard Access is the default and is enough if the app serves only an Instagram professional account the Owner owns or manages (on the Instagram Login route the account must be added to the app in the App Dashboard). Advanced Access, needed for accounts the Owner does not own or manage or for users without an app role, requires App Review and Business Verification. Unified Login also requires a business portfolio. | https://developers.facebook.com/docs/instagram-platform/overview ; https://developers.facebook.com/docs/instagram-platform/instagram-api-with-instagram-login/business-login (read 2026-12-13) | Both | Confirmed | Run 2026-12-13 steps 1 and 2: `instagram_basic` and `instagram_content_publish` were granted to a development-mode app with the Owner as administrator, without App Review. |
| Development-mode publishing to own accounts without app review, and any limit in that mode | Meta states that an app serving only the Owner's own professional account needs only Standard Access, and that a development-mode app can use Standard Access permissions for users with a role on the app. No development-mode publishing quota is stated on the pages read. Meta also says data generated in development mode, such as test posts, is visible only to role users until the app goes Live. Whether an Instagram post published by a development-mode app is publicly visible to followers is not stated. | https://developers.facebook.com/docs/instagram-platform/overview ; https://developers.facebook.com/docs/development/build-and-test/app-modes (read 2026-12-13) | Both | Unresolved | The permission question is answered by Meta's pages and by Run 2026-12-13, which was granted the Instagram permissions in development mode without review. Public visibility of development-mode posts is not, and a read-only check cannot test it. Record it as an open question for G2 and G3, where the Owner decides whether Live mode is acceptable. |
| Carousel and Reel support, with media constraints | Carousels: supported, up to 20 images and videos mixed, one post for rate-limit purposes, no per-child captions, cropped to the first item's ratio, and Reels cannot be carousel items. Reels: supported with media_type REELS and a video URL or resumable upload. Reel video: MOV or MP4 with no edit lists and the moov atom at the front, H.264 or HEVC, AAC audio, 23 to 60 frames per second, at most 1920 pixels wide, aspect ratio between 0.01:1 and 10:1 with 9:16 recommended, duration 3 seconds to 15 minutes, file size at most 300 MB. Reel cover image: JPEG, up to 8 MB, 9:16 recommended. R15 note: all three Instagram targets in R15 (photos, carousels and Reels) are documented as publishable through the API, so the documentation does not rule out any of them. Whether they work for the Owner's account in development mode is not exercised, because the check publishes nothing. | https://developers.facebook.com/docs/instagram-platform/content-publishing ; https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media (read 2026-12-13) | Docs | Confirmed | None. A video container is processed asynchronously, so G3 must poll the container status before publishing. |

### Prerequisites and required permissions

This list is derived only from the findings tables above and is the comparison baseline for the eligibility check results. Each item names the finding it comes from. Items marked "not visible to the check" cannot be observed by a read-only call and stay Owner confirmations.

The permissions follow least privilege and are split in two parts. Part (a), "Initial MVP", lists only what official documentation establishes for the MVP route: Facebook single-photo posts with captions, Instagram single-photo posts with captions, application-side scheduling and the manual export fallback. Part (b), "Optional future features", keeps the permissions for later features as future requirements. They are not prerequisites for the MVP unless official documentation establishes that the MVP route needs them. Each permission carries one of three marks:

- Established-required: an official page read names it as required for the route.
- Listed alongside: an official page lists it next to the required ones for the content type, without stating that photo posting itself needs it. It is not requested for the MVP until documentation or an Owner-authorized check establishes the need.
- Conditional: Meta says it is needed only in a stated situation, and whether that situation applies is not settled.

#### (a) Initial MVP prerequisites and permissions

#### Shared prerequisites

- App mode: a Meta developer app in development mode, with the Owner holding a role on the app (admin). Standard Access is expected to suffice for the Owner's own accounts, so no App Review or Business Verification is needed. Advanced Access is not needed unless accounts or users outside the app's roles are involved. (App review rows, both tables.)
- Public visibility of posts made by a development-mode app is Unresolved in both tables, so it is not a baseline expectation. It is not visible to the check.
- Token handling: the exchange of a short-lived token for a long-lived token needs the app secret and must run server-side. Token lifetimes may change without notice. (Token expiry rows, both tables.)

#### Facebook Page

- Account: a Facebook Page the Owner owns, or on which the Owner holds a Page task that permits the action. No Business Manager link and no Instagram link is stated as a prerequisite for Page posting.
- Roles and tasks: the user can perform the CREATE_CONTENT, MANAGE and MODERATE tasks on the Page. A Page admin can perform all tasks.
- Permissions for single-photo posts with captions (MVP):
  - `pages_manage_posts`: established-required. The Page posts guide and the Reels guide both name it for publishing, and the Page photos endpoint is part of Page posting (Facebook Page table, row "Required permissions").
  - What the Page posts guide says about the others: it lists `pages_manage_posts`, `pages_manage_engagement`, `pages_read_engagement` and `pages_read_user_engagement` together for Page posts, and `publish_video` for video. The pages read do not state which of the three engagement permissions photo posting itself needs, so `pages_manage_engagement` and `pages_read_user_engagement` are "listed alongside" and are not MVP prerequisites. They are not requested for the MVP and are not a failure of the check.
  - `pages_read_engagement` and `pages_show_list`: "listed alongside". The Reels guide lists them with `pages_manage_posts`, and the Instagram Facebook Login route also names `pages_read_engagement`. Run 2026-12-13 had them granted. The Facebook pages read do not establish that photo posting itself needs either one. `pages_read_engagement` is established-required for the Instagram Facebook Login route (see below), so it stays in the MVP set for that reason. `pages_show_list` is not established-required for any MVP route in the pages read, and G2 re-reads the Page photos reference and the Pages API guides to settle whether it is needed.
- Token type: a Page access token, obtained by exchanging a user access token. A user access token is needed to obtain it. A system user access token is also documented. A long-lived Page token generated from a long-lived user token has no expiry date. Long-lived user tokens last about 60 days and short-lived tokens about one to two hours.
- Page Publishing Authorization: not stated as a requirement for Facebook Page posting in the findings above.

#### Instagram, common to both routes

- Account: an Instagram professional account (Business or Creator).
- Page Publishing Authorization: if the linked Page requires it, publishing fails until it is completed. If the Page requires two-factor authentication, the user must have completed it. Whether the Page requires either is not visible to the check, so the Owner confirms both in the Page settings.
- App mode and access: development mode with Standard Access, with the Owner as a role user on the app.

#### Instagram, Facebook Login route (assumed provisionally by the Decision record)

- Account linkage: the Instagram professional account is connected to the Owner's Facebook Page. The user can perform the MANAGE or CREATE_CONTENT task on the linked Page, which is an admin-equivalent task.
- Permissions for single-photo posts with captions (MVP): `instagram_basic`, `instagram_content_publish` and `pages_read_engagement` are established-required (the content publishing guide names them for this route). `ads_management` or `ads_read` is conditional: Meta lists it only if the user holds the Page role through Business Manager. The Page is managed through a business portfolio, so whether it applies is unresolved and is carried into G2 (Open question 6). It is not requested for the MVP unless that situation is confirmed.
- Token type: a Facebook User access token is the Decision record's cautious assumption, with a 60-day long-lived lifetime. Meta's pages disagree and name a Page access token in one place (Conflict). The check records the type of the token used.

#### Instagram, Instagram Login route (candidate)

- Account linkage: none. No Page link is required, and the account is added to the app in the App Dashboard.
- Permissions: `instagram_business_basic` and `instagram_business_content_publish`.
- Token type: an Instagram User access token. A long-lived token lasts 60 days and can be refreshed if it is valid, at least 24 hours old and `instagram_business_basic` was granted.

#### (b) Optional future features (not MVP prerequisites)

These are preserved as future requirements. None is a prerequisite for the MVP unless official documentation establishes that the MVP route needs it. None is requested without an Owner-authorized check.

| Future feature | Permissions named by the findings | Mark | Notes |
|---|---|---|---|
| Facebook video posts | `publish_video` | Listed by the Page posts guide for video | Future. Not requested. Grantability without App Review is untested. |
| Facebook Reels | `pages_show_list`, `pages_read_engagement`, `pages_manage_posts` (Reels guide) | Established-required for Reels | Future. The three were granted in Run 2026-12-13, which did not publish a Reel. |
| Instagram video, Reels, Stories | Same Instagram permissions as photos on the Facebook Login route | Established-required for the route | Future content types. Each is enabled only after an Owner-approved controlled test. |
| Instagram and Facebook carousels | Instagram: same as photos. Facebook: multi-photo posts are not documented on the pages read | Instagram established, Facebook unresolved | Future. |
| Engagement management (read or moderate comments and reactions) | `pages_manage_engagement`, `pages_read_user_engagement` | Listed alongside for Page posts | Future. Not part of the MVP, which does not read or moderate engagement. |
| Ads or business-portfolio features | `ads_management`, `ads_read`, `business_management` | Conditional or not established | `ads_management` and `ads_read` are listed by Meta when the Page role is held through Business Manager (MVP-relevant only if confirmed). `business_management` is a candidate for Page discovery (see "Carried into G2: Page discovery investigation (priority)"), not a publishing permission. No ads feature is planned. |

#### Expected observations for the check

- The permissions granted to the token include every established-required MVP permission listed above for the platform and route under test, with no App Review. Permissions in part (b) and the "listed alongside" and "conditional" permissions are not expected observations.
- The Page is reachable with the required tasks, and the Instagram account is professional and linked to the Page (Facebook Login route).
- The content publishing limit endpoint reports a `quota_total` that settles the 100 versus 50 Conflict in the Instagram rate limits row.

## Eligibility check procedure

The Owner runs this check against the Owner's own Facebook Page and Instagram professional account, using a Meta developer app in development mode. It uses only read-only `GET` calls to `graph.facebook.com`, with one credential exchange in step 7 that creates no content. The publish and container-creation endpoints (`/{ig-user-id}/media`, `/{ig-user-id}/media_publish`, `/{page-id}/feed`, `/{page-id}/photos`, `/{page-id}/video_reels`) are never called, and nothing is created, scheduled, edited or deleted on any Meta account. The procedure follows the provisional Instagram route (Instagram API with Facebook Login, host `graph.facebook.com`). Endpoint and field names were checked against Meta's pages listed under each step on 2026-12-13.

Do not paste a token, an app secret or an unredacted response into chat, into this document, into an issue or into any file in the repository. If you are unsure whether something is safe to share, do not share it. The Secret handling section explains where tokens live and how to revoke them.

### Preconditions

Confirm each item before starting. If one cannot be met, stop and tell the spec author which one, without sharing any token. The blocker is then recorded and no workaround that posts content is attempted.

1. You have a Meta developer app in development mode, and you are an administrator of it. You can see it at https://developers.facebook.com/apps.
2. You have the Penguin Plank Facebook Page, and you can do admin-level tasks on it.
3. Your Instagram account is a professional account (Business or Creator) and is connected to that Page.
4. You have a place for tokens that is outside the repository: the hidden prompt and session environment variable shown below, or the Windows credential store. The check never needs a token saved to a file.
5. You are using a private Windows PowerShell window (Windows PowerShell 5.1 or PowerShell 7) on your own computer. Do not run `Start-Transcript` and do not screen-record or screenshot a window that shows a token.

### Getting a check-only token

Create a user access token for this check only, using the Graph API Explorer at https://developers.facebook.com/tools/explorer. Choose your development-mode app, choose "User Token", and add these permissions: `pages_show_list`, `pages_read_engagement`, `pages_manage_posts`, `instagram_basic` and `instagram_content_publish`. Click Generate Access Token and approve the pages and the Instagram account that belong to you. The Explorer holds the token for you, and you do not need to copy it to run steps 1 to 6 in the Explorer.

Granting `pages_manage_posts` and `instagram_content_publish` only lets the token publish. It does not publish anything. They are requested so that step 2 can show whether Meta grants them to a development-mode app without review. Do not use the Explorer's POST or DELETE options at any point.

### Two ways to run each step

Each step shows the call once. Run it either way. Both use the same address.

- Graph API Explorer: pick `GET`, paste the path shown (for example `me/permissions`), and click Submit. Nothing needs to be typed into a command line. Use this way if you are unsure about PowerShell.
- Windows PowerShell: set the token once with a hidden prompt, then run the helper below. The prompt is not a command, so the token is not written to your PowerShell command history.

```powershell
# Run once per PowerShell window. The input is hidden. Nothing is echoed.
$GraphVersion = 'v27.0'
$secureToken = Read-Host -Prompt 'Paste the check-only token (hidden)' -AsSecureString
$env:PP_META_CHECK_TOKEN = [System.Net.NetworkCredential]::new('', $secureToken).Password
Remove-Variable secureToken

function Invoke-MetaGet
{
    param(
        [Parameter(Mandatory)][string]$Path,
        [string]$Query = ''
    )

    $uri = "https://graph.facebook.com/$GraphVersion/$Path"
    if ($Query)
    {
        $uri = "${uri}?$Query"
    }

    # GET only. The token travels in the Authorization header, not in the address.
    Invoke-RestMethod -Method Get -Uri $uri -Headers @{ Authorization = "Bearer $env:PP_META_CHECK_TOKEN" }
}
```

Notes on the helper:

- The Meta pages read for this check show the token only as an `access_token` query parameter, and do not state that an `Authorization: Bearer` header is accepted. The helper tries the header so the token is not in an address, a history entry or an error message. If a call fails with Graph error code 190 or says an access token is required, the header is not accepted for that call. Run that step in the Graph API Explorer instead, which adds the token for you. Do not switch to putting the token in a PowerShell command line.
- Only ever show the fields each step asks for. Do not run `Invoke-MetaGet` with `-Verbose` or `-Debug`, and do not pipe the output to a file in the repository.
- Replace the placeholders in angle brackets, such as `<PAGE_ID>` and `<IG_USER_ID>`, with your own IDs. Your IDs come from steps 3 and 4. Page and Instagram IDs are not secrets, but this document does not record them.
- Close the PowerShell window when you finish, or run `Remove-Item Env:PP_META_CHECK_TOKEN`.

### Steps

Make a note of each result in the template at the end of this section as you go. Write down only the facts the template asks for.

1. **Inspect the token.** Purpose: record the token type, the app it belongs to, the permissions it carries and the expiry Meta reports. Records: token type, expiry, granted scopes. Source: https://developers.facebook.com/docs/facebook-login/guides/access-tokens/debugging.
   - Security warning: Meta's Access Token Debugger at https://developers.facebook.com/tools/debug/accesstoken can place the token in the browser URL even when the token is entered through the input field. That puts the token in browser history and address bars. Do NOT use the browser debugger for a token that matters. If it is used at all, use only a throwaway check-only token and revoke that token afterwards (see Secret handling). The preferred route is the server-side diagnostic designed for G2, which needs Owner authorization before any live call.
   - PowerShell way. The token being inspected is a query value in this one call, so do not print `$uri` and do not capture it anywhere. The call shows only the fields below. Meta's pages read show `input_token` as a query parameter and do not state that a header or POST body is accepted for it, so verify that before relying on a different form:

     ```powershell
     $debug = Invoke-MetaGet -Path 'debug_token' -Query "input_token=$env:PP_META_CHECK_TOKEN"
     $debug.data | Select-Object type, application, is_valid, expires_at, data_access_expires_at, scopes
     ```

   - Write down: `type` (for example `USER`), whether `is_valid` is true, and `expires_at` (a value of `0` means the token does not expire; otherwise it is a Unix time that you convert to a date). The `data_access_expires_at` value is a separate data-access date. Do not record the token itself.

2. **List the permissions granted.** Purpose: compare what you granted with the required permissions listed under "Prerequisites and required permissions". Records: granted list, required but not granted list. Source: https://developers.facebook.com/docs/graph-api/reference/user/permissions/.
   - Graph API Explorer or PowerShell: `me/permissions`

     ```powershell
     (Invoke-MetaGet -Path 'me/permissions').data
     ```

   - Each entry has a permission name and a status of `granted`, `declined` or `expired`. Copy the names that are `granted`. Then list each required permission for Facebook Page and for Instagram (Facebook Login route) that is not `granted`. If an entry is `declined`, note it. A permission that is granted without App Review confirms the Standard Access finding.

3. **List the Pages the app can reach.** Purpose: confirm your Page is reachable and which tasks the token carries on it. Records: reachable yes or no, Page-level tasks. Source: https://developers.facebook.com/docs/graph-api/reference/user/accounts/ and https://developers.facebook.com/docs/instagram-platform/instagram-api-with-facebook-login/get-started.
   - Graph API Explorer or PowerShell: `me/accounts` with the field list `id,name,tasks`.

     ```powershell
     (Invoke-MetaGet -Path 'me/accounts' -Query 'fields=id,name,tasks').data
     ```

   - Always include `fields=id,name,tasks`. Without it, Meta returns a Page access token for every Page in the response. If you ever see a long `access_token` value in a response, treat that output as secret: do not share it, and follow the revocation steps.
   - Write down whether your Page appears, and its `tasks` list (you expect `CREATE_CONTENT`, `MANAGE` and `MODERATE`, and an admin normally has all tasks). Note your Page ID for the next step, but do not copy it into this document.

4. **Read the Page's linked Instagram account.** Purpose: confirm the Instagram account is linked to the Page. Records: linked yes or no. Source: https://developers.facebook.com/docs/instagram-platform/instagram-api-with-facebook-login/get-started.
   - Graph API Explorer or PowerShell: `<PAGE_ID>` with `fields=instagram_business_account`.

     ```powershell
     Invoke-MetaGet -Path '<PAGE_ID>' -Query 'fields=id,instagram_business_account'
     ```

   - If the result contains `instagram_business_account` with an `id`, the account is linked. Note that ID as `<IG_USER_ID>` for the next steps. If the field is missing, the Page has no linked Instagram professional account. Record "linked: no" and the Owner action to link it in the Page or Instagram settings.

5. **Read the Instagram account.** Purpose: confirm the app can reach the account and that it is a professional account. Records: reachable yes or no, account type. Source: https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user.
   - Graph API Explorer or PowerShell: `<IG_USER_ID>` with `fields=id,username`.

     ```powershell
     Invoke-MetaGet -Path '<IG_USER_ID>' -Query 'fields=id,username'
     ```

   - Meta describes this resource as an Instagram Business or Creator account, and it lists no field that reports which of the two it is. A successful response therefore shows the account is reachable and professional, but not whether it is Business or Creator. Record the type as "professional (Business or Creator not distinguished by the API)". To record which one it is, open the Instagram app and check Settings, then Account type and tools. Do not record the username here; write "the Penguin Plank Instagram account".

6. **Read the publishing limit, if exposed.** Purpose: record the current quota and settle the 100 versus 50 Conflict in the Instagram rate limits row. Records: reported value. Source: https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/content_publishing_limit.
   - Graph API Explorer or PowerShell: `<IG_USER_ID>/content_publishing_limit` with `fields=config,quota_usage`.

     ```powershell
     (Invoke-MetaGet -Path '<IG_USER_ID>/content_publishing_limit' -Query 'fields=config,quota_usage').data
     ```

   - This reads usage only. It does not create a container or publish. Write down `quota_total` and `quota_duration` from `config`, and `quota_usage`. If the call returns a permission error, write "not exposed" or the error code and message with any IDs removed. Then add a row to "Steps not run".

7. **Check whether a longer-lived token can be obtained.** Purpose: record the renewal path and the resulting expiry. Records: obtainable yes or no, resulting expiry. Source: https://developers.facebook.com/docs/facebook-login/guides/access-tokens/get-long-lived.
   - Meta documents this as a `GET` to `oauth/access_token` with `grant_type=fb_exchange_token`, your app ID, your app secret and the short-lived token. It creates a new token and no content. Meta says to make this call from a server because it uses the app secret. This one-off call from your own computer is acceptable for a check only if the app secret never appears on a command line or in any file, and you reset the app secret afterwards (see Secret handling). If you would rather not handle the app secret, skip this step and record it under "Steps not run" with the reason "Owner chose not to handle the app secret locally". The renewal answer then stays as documented and is settled in G2.
   - Run it with hidden prompts for the app ID and the app secret. The result shows only whether a token came back and when it expires; it never prints the token:

     ```powershell
     $appId = Read-Host -Prompt 'App ID'
     $secureSecret = Read-Host -Prompt 'App secret (hidden)' -AsSecureString
     $appSecret = [System.Net.NetworkCredential]::new('', $secureSecret).Password
     $exchangeQuery = "grant_type=fb_exchange_token&client_id=$appId&client_secret=$appSecret&fb_exchange_token=$env:PP_META_CHECK_TOKEN"
     $exchange = Invoke-MetaGet -Path 'oauth/access_token' -Query $exchangeQuery
     [pscustomobject]@{
         TokenReturned    = [bool]$exchange.access_token
         TokenType        = $exchange.token_type
         ExpiresInSeconds = $exchange.expires_in
         ExpiresInDays    = [math]::Round($exchange.expires_in / 86400, 1)
     }
     Remove-Variable secureSecret, appSecret, exchangeQuery, exchange
     ```

   - Write down "obtainable: yes" and the number of days (Meta states about 60 days for a long-lived user token). If the call fails because the token expired, an expired token cannot be exchanged, so generate a new check-only token and note only that the token changed. Do not save or print the new token.

### Steps that are not run

These actions are never run in this check. Record each one under "Steps not run" in every results block, with the reason.

| Not run | Reason |
|---|---|
| Creating a Page feed post, photo or Reel, or scheduling any of them | Creates content (R5.1). Scheduling and format limits stay as documented. |
| Creating an Instagram container (`/{ig-user-id}/media`) or publishing it (`/{ig-user-id}/media_publish`) | Creates content (R5.1). Image, carousel and Reel limits stay as documented. |
| Any `POST`, edit or `DELETE` on a post, comment or message | Changes content (R5.1). |
| Whether a development-mode post is visible to the public | Needs a real post. It is an open question for G2 and G3. |
| Whether the Page requires Page Publishing Authorization or two-factor authentication | Not visible to a read-only call. The Owner confirms it in the Page settings. |
| Whether a Page token or a user token is accepted for Instagram publishing | Only a real publish settles it. It is an open question for G2 and G3. |

### Redaction rules

Apply these rules before anything leaves your computer. Output that breaks a rule is not shared. The spec author rejects it and asks you to revoke the token.

1. Never share or write down: a token (user, Page, app or long-lived), an app secret, an authorization code, or any long string that begins with letters such as `EAA` or `IG`. The last four characters of a token may be recorded, and only if they help tell two tokens apart.
2. Remove any token embedded in an address or response, including `access_token=` values, `input_token=` values, `fb_exchange_token=` values and `client_secret=` values.
3. Replace Page IDs, Instagram IDs, app IDs, user IDs and usernames with generic words such as "the Penguin Plank Page". These IDs are not secrets, but the document does not need them.
4. Share facts, not raw output. Write the values the template asks for in your own words. Paste raw output only if you have read every line and removed what rules 1 to 3 cover.
5. Do not share screenshots of a token, the Access Token Debugger result, the Explorer's token field or the app dashboard's secret field.
6. If you shared or saved a Secret by mistake, revoke it immediately using the steps in Secret handling, tell the spec author that it happened without repeating the value, and generate a new check-only token.

### Results block template

Add one block per run to the Eligibility check results section, with the run date in the heading. Use values only. Do not add a Secret.

```markdown
### Run YYYY-MM-DD
- Token type: <type>; expiry reported by Meta: <date or "does not expire">; last four characters at most: <xxxx or omitted>
- Granted permissions: <list>
- Required but not granted: <list or "none">
- Facebook Page reachable: <yes/no>; Page-level permissions: <list>
- Instagram account type: <Business/Creator/Personal/unknown>; linked to Page: <yes/no>; reachable: <yes/no>
- Publishing limit reported: <value or "not exposed">
- Longer-lived token obtainable: <yes/no, resulting expiry>
- Steps not run: <step, reason> or "none"
- Prerequisite gaps: <prerequisite, observed state, Owner action> or "none"
```

Notes for filling the template:

- If step 5 could not tell Business from Creator, write "professional (type not exposed by the API)" or the type read in the Instagram app.
- List each permission under "Page-level permissions" as the task names from step 3, such as `CREATE_CONTENT`, `MANAGE` and `MODERATE`.
- A missing prerequisite goes under "Prerequisite gaps" with the prerequisite, what you observed and what you must do.
- If a token expired during the run, note "token replaced during run" and give only the new token's type.

## Eligibility check results

Each run is recorded as a `### Run YYYY-MM-DD` block.

### Run 2026-12-13
- Context: app "Penguin Plank Social Planner" in Development (Unpublished) mode; Owner role Administrator; business portfolio verified; Facebook Pages and Instagram API use cases configured; Graph API v27.0. The Owner reported the results below and they contain no Secret.
- Token type: USER; valid: true; expiry reported by Meta: 2026-12-13 17:00 UTC (data access expires 2027-03-13 15:11:44 UTC); last four characters: omitted
- Granted permissions: `pages_show_list`, `pages_read_engagement`, `pages_manage_posts`, `instagram_basic`, `instagram_content_publish`, `public_profile`
- Required but not granted: `pages_manage_engagement` and `pages_read_user_engagement` (Page posts) and `publish_video` (video posts). The check-only token did not request them, so they are not evidence of a refusal. Under the least-privilege baseline (see "Prerequisites and required permissions") they are "listed alongside" or future-feature permissions and not MVP prerequisites. The Reels set (`pages_show_list`, `pages_read_engagement`, `pages_manage_posts`) and the Instagram Facebook Login set (`instagram_basic`, `instagram_content_publish`, `pages_read_engagement`) are all granted, without App Review.
- Facebook Page reachable: yes, by direct lookup with the known Page ID. `me/accounts?fields=id,name,tasks` returned empty data, also with `limit=100`, so the Page does not appear in that list. Page-level permissions: not verified through the API; cause not confirmed. Meta Business Suite independently confirms the Owner has full access to the Page.
- Instagram account type: professional, accessible (Business versus Creator not verified); linked to Page: yes (`instagram_business_account` returned by the direct Page lookup); reachable: yes (direct lookup succeeded, username `penguinplank`)
- Publishing limit reported: `quota_total` 100, `quota_duration` 86400 seconds, `quota_usage` 0
- Longer-lived token obtainable: not attempted (step 7 deferred)
- Steps not run: step 7 (longer-lived token exchange), deferred by the Owner. Also the standing exclusions in the procedure: no content was created, published, scheduled, edited or deleted, and the publish and container endpoints were not called.
- Prerequisite gaps:
  - Page tasks (`CREATE_CONTENT`, `MANAGE`, `MODERATE`): not observable because `me/accounts` returned nothing; Business Suite shows full access. Owner action: none required now. Cause of the empty list is open and is for the reconciliation task.
  - Instagram Business versus Creator: unverified. Owner action: check Settings, then Account type and tools, in the Instagram app.
  - Page Publishing Authorization and two-factor requirement: not visible to the check. Owner action: confirm in the Page settings.
- Token incident: a temporary token was exposed through the debugger URL and was revoked as a precaution. The app secret was never accessed. The Revocation record section is not changed by this run.

### Reconciliation of Run 2026-12-13 with the documentation findings

Recorded by task 5.3 on 2026-12-13. This reconciles the capability tables above with the Run 2026-12-13 block. It changes no requirement. Step 7 and the standing exclusions were not run, so rows that depend on them keep their Docs-only evidence.

| Table | Row | Evidence | Status | What the run showed |
|---|---|---|---|---|
| Facebook Page | Required permissions | Docs to Both | Confirmed | The Reels set is granted. Three Page-post and video permissions were not requested, so they are untested. |
| Facebook Page | Account type and linkage prerequisites | Docs to Both | Confirmed to Unresolved | Page reachable by direct lookup, but `me/accounts` was empty, so the Page token route and the Page tasks were not observed. See the open item below. |
| Facebook Page | App review or business verification | Docs to Both | Confirmed | Granted to a development-mode app without App Review. |
| Facebook Page | Token types | Docs to Both | Confirmed | USER token observed. Page token not obtained. |
| Facebook Page | Development-mode publishing | Docs to Both | Unresolved | Permission half confirmed. Public visibility still needs a real post. |
| Instagram | Required permissions | Docs to Both | Confirmed | Facebook Login set granted. `ads_management` and `ads_read` untested and possibly relevant because the Page is in a business portfolio. |
| Instagram | Account type and linkage prerequisites | Docs to Both | Confirmed | Linked, professional, reachable. Business versus Creator and Page Publishing Authorization not observed. |
| Instagram | Rate limits | Docs to Both | Conflict to Confirmed | Live `quota_total` 100 over 86400 seconds. See the note below. |
| Instagram | Token types | Docs to Both | Conflict (kept) | USER token worked for the reads. Whether a Page token is accepted for publishing is still untested. |
| Instagram | App review or business verification | Docs to Both | Confirmed | Granted in development mode without App Review. |
| Instagram | Development-mode publishing | Docs to Both | Unresolved | Permission half confirmed. Public visibility still needs a real post. |
| Both | Token expiry and renewal, rate limits (Facebook), content types, media rows | Docs | unchanged | Step 7 was deferred and nothing was published. |

Instagram rate limit: the 100 versus 50 conflict is recorded as resolved for this account only, because the live value supports the guide's 100. Meta's media_publish, media and content_publishing_limit references still say 50. This run does not show which Meta page is out of date, and one reading of one account does not change what Meta documents.

#### Open item: empty `me/accounts` result (cause NOT confirmed)

Observation: with a USER token carrying `pages_show_list`, `pages_read_engagement`, `pages_manage_posts`, `instagram_basic` and `instagram_content_publish`, `GET me/accounts?fields=id,name,tasks` returned empty data, also with `limit=100`. The same token reached the Page and the linked Instagram account by direct lookup, and Business Suite shows the Owner has full access to the Page. The Page is managed through a business portfolio. Meta documents `me/accounts` (`/{user-id}/accounts`) as the way to list Pages a user can perform tasks on and to obtain Page tokens (https://developers.facebook.com/documentation/pages-api/manage-pages, read 2026-12-13).

This is not a change to requirements and not a decision. No cause is claimed. The candidates below are hypotheses from documentation and community posts, ordered by how directly the sources address the symptom, not by likelihood. Meta community posts are lower authority: they are user reports, are not reviewed by Meta, and may be out of date. Where an official page was read and did not state the point, that is said.

| # | Candidate cause | Sources | Authority | Fit with this run |
|---|---|---|---|---|
| 1 | `me/accounts` omits Pages linked to a business portfolio unless the token has `business_management` and the user has a role on that business. | Community threads: https://developers.facebook.com/community/threads/985555656616468/ ; https://developers.facebook.com/community/threads/625470102896014/ ; https://developers.facebook.com/community/threads/1101493734381397/ ; https://developers.facebook.com/community/threads/672345581624608/ (found 2026-12-13). Official: the Permissions Reference describes `business_management` as for the Business Manager API, and does not say it affects `me/accounts` (https://developers.facebook.com/docs/permissions, read 2026-12-13). The `/{user-id}/accounts` reference page read returned no mention of it. | Community, lower. One thread paraphrases what reads like a Meta changelog entry, which was not found on an official page. | The run's granted list does not include `business_management`, so this is consistent. It is not tested. Another community thread reports an empty list even with `business_management` approved (https://developers.facebook.com/community/threads/795830878606904/), so it may not be sufficient. |
| 2 | The Page is accessed through the business portfolio rather than a classic Page role, so the user is not a direct Page admin for the purpose of the `accounts` list. | Meta's Business Management guide on Pages describes business-owned Pages and says a Page admin or manager for more than 7 days leads to the business owning the Page: https://developers.facebook.com/docs/business-management-apis/business-asset-management/guides/pages (read 2026-12-13). Reference pages for `/{business-id}/owned_pages` and `/{business-id}/client_pages`: https://developers.facebook.com/docs/marketing-api/reference/business/owned_pages/ ; https://developers.facebook.com/docs/marketing-api/reference/business/client_pages/ | Official for the ownership model. The link to `me/accounts` behaviour is an inference, not stated by Meta in the pages read. | Business Suite shows full access, which does not say whether the access is a direct Page role or comes from the portfolio. Not observed. |
| 3 | The Page was not selected in the login dialog (or Use cases Page selection step), so it is not among the Pages the token is granted. Meta's debugging page shows a token's `granular_scopes` listing, per permission, the Pages the app can access. | Official token debugging page: https://developers.facebook.com/docs/facebook-login/access-tokens/debugging-and-error-handling (read 2026-12-13). Community: https://developers.facebook.com/community/threads/786950033064001/ (Pages pre-selected or missing in the dialog). Official Facebook Login for Business page, which says user-token access is inherited from the user and configurations select assets: https://developers.facebook.com/docs/facebook-login/facebook-login-for-business/ (read 2026-12-13). | Official for `granular_scopes`. Community for the dialog behaviour. | The direct Page lookup working could mean the Page was granted, or could succeed for another reason. Additional evidence from the existing run (see below): the Access Token Debugger showed each granular scope as "Applies to all objects", which weakens this hypothesis. It is not eliminated and not confirmed. |
| 4 | Page migration to the new Pages experience, or Page-specific listing problems. | Community: https://developers.facebook.com/community/threads/391600993577324/ ; https://developers.facebook.com/community/threads/621369446418732/ | Community, lower. Reports are anecdotal and one says the fix was a new Page. | No evidence either way in this run. Listed only because posts report the symptom. |

#### Additional evidence from the existing run (not a new API check)

This is additional evidence from the existing 2026-12-13 run. No new API call was made to obtain it. The Owner reported that the Access Token Debugger showed these granular scopes for the check-only token, each marked "Applies to all objects": `pages_show_list`, `pages_read_engagement`, `pages_manage_posts`, `instagram_basic` and `instagram_content_publish`. No IDs or token value are recorded here.

Reassessment of candidate 3 (Page selection during login caused the empty `me/accounts`): a scope that applies to all objects is not restricted to a chosen set of Pages, so a Page left unticked in the login dialog is a less likely explanation. This weakens candidate 3. It does not eliminate it, because the debugger display does not show what `me/accounts` filters on, and it does not confirm any other candidate. The cause stays UNCONFIRMED. Candidates 1, 2 and 4 are unchanged by this evidence. Follow-up check 1 below is reduced to confirming the scope targets on a new token, and follow-up checks 3 to 5 keep their value.

What this run does not establish: whether the direct lookup would also work without the Page being in the token's grants, and whether a Page token can be obtained by another route. The G3 plan for obtaining a Page token stays open until a cause is known (Facebook Page, Account type and linkage row).

Follow-up checks the Owner could run, all read-only `GET` calls or screen views, on the Owner's own accounts, under the same redaction rules and with a new check-only token if the old one is revoked. None creates content. No additional permission is requested and no live API check is run without the Owner's authorization. The same investigation is carried into G2 under "Carried into G2: Page discovery investigation (priority)".

1. Read `granular_scopes` target counts. The browser Access Token Debugger must not be used for a token that matters, because it can place the token in the browser URL even when the token is entered in the input field (the earlier incident exposed a token this way). Use the server-side diagnostic designed in "Server-side eligibility diagnostic (designed for G2)" once it exists, or, if the browser debugger is used at all, only a throwaway check-only token that is revoked afterwards. Record only, for each of `pages_show_list`, `pages_read_engagement` and `pages_manage_posts`, whether the scope applies to all objects or how many targets it has, and whether the Penguin Plank Page is among them. Do not record IDs. The existing run already showed "Applies to all objects" for all five scopes (see "Additional evidence from the existing run").
2. Review the Page selection in the login. In the Graph API Explorer, generate a new check-only token and note which Pages are ticked in the dialog. Afterwards, open Business Integrations at https://www.facebook.com/settings?tab=business_tools and record which Pages the app currently has. Record names as "the Penguin Plank Page" only.
3. Test candidate 1. Add `business_management` to a new check-only token (dependencies `pages_show_list` and `pages_read_engagement` are already requested), repeat step 3 of the procedure (`me/accounts?fields=id,name,tasks`) and record whether the Page now appears and with which `tasks`. Record separately that `business_management` was added for this test.
4. Read the portfolio's Page lists. With `business_management` and an admin role on the portfolio, run `GET /{business-id}/owned_pages?fields=id,name` and `GET /{business-id}/client_pages?fields=id,name`. Record only which of the two lists contains the Penguin Plank Page, or neither. The business ID is found in Business Settings and is recorded as "the Penguin Plank business portfolio". This separates candidate 2 from the others.
5. Check how the Owner holds Page access. In Business Suite or Business Settings, record whether the Owner appears with a direct Page role, or only through the portfolio, and whether the Page is owned by or shared with the portfolio. This is a screen view, not an API call.
6. Record the outcomes in a new `### Run YYYY-MM-DD` block or as an addendum to this item, and mark which candidate each result supports or rules out. Only then update the Page-token row and the Decision record.

Until one of these is run, the Decision record (task 6.1) should treat the Page-token route for Facebook Page publishing as an unresolved prerequisite and does not name a cause.

## Secret handling

This document contains no Secret. Tokens are described only by type, permissions, expiry and, at most, the last four characters. Meta tokens are not stored in the Penguin Plank database, in source files, in configuration files, in test fixtures, in scripts or in screenshots.

### Where tokens live during the check

- The check-only user token exists in three places only: the Graph API Explorer in the Owner's browser session, Meta's servers, and (for PowerShell runs) the process environment variable `PP_META_CHECK_TOKEN` in one private PowerShell window, set from a hidden prompt.
- The app secret, if step 7 is run, exists only in a hidden prompt and a PowerShell variable that is removed straight after use. It is never put in a command line, an environment variable, a file or the repository.
- Do not paste a token that matters into Meta's browser Access Token Debugger. The debugger can place the token in the browser URL even when it is entered in the input field, which exposes it through browser history and address bars. If it is used at all, use only a throwaway check-only token and revoke that token afterwards using the revocation steps below.
- Nothing is written to a file inside the repository. Do not run `Start-Transcript`, and do not copy console output into chat or into this document unless it has been redacted under the redaction rules.
- Set `PP_META_CHECK_TOKEN` only for the session. Closing the window, or running `Remove-Item Env:PP_META_CHECK_TOKEN`, removes it. Do not use `setx` or the Windows environment settings, because they keep the value after the session.
- If the Owner prefers a store over an environment variable, the Windows Credential Manager (outside the repository) is acceptable for the length of the check. Delete the entry afterwards.

### Revocation steps for check-only tokens

Do these when the check is finished, and also at once if a Secret is ever shared or saved by mistake. Revoking a token that has already been shown to anyone else is required before the Decision record is approved.

1. Close the Graph API Explorer's token: in the Explorer, generate a new token or sign out of the app's Explorer session, and close the browser tab.
2. Remove the permissions the check granted to the app: open https://www.facebook.com/settings?tab=business_tools (Business Integrations, or "Apps and Websites" in your Facebook settings), find the development app, and remove it, or remove its granted permissions. This invalidates the user tokens issued to it.
3. Clear the local copies: close the PowerShell window, run `Remove-Item Env:PP_META_CHECK_TOKEN` if the window stays open, and delete any Credential Manager entry created for the check.
4. If step 7 was run, or the app secret was handled at all: in the app's dashboard under App settings, then Basic, reset the app secret. A reset invalidates the old secret.
5. If an exchanged long-lived token was created and the Owner does not need it, it is invalidated by step 2. A long-lived Page token has no expiry date, so removing the app's access in step 2 is how it is revoked.
6. Tell the spec author that revocation was done and the date. The spec author records it below. Do not send any token value.

If the Facebook menu names differ from those above, Meta may have renamed them. The goal is the same: the app no longer holds access to the Owner's Page and Instagram account, and the old app secret no longer works.

### Revocation record

Reported by the Owner on 2026-12-13:

- Revoked: the check-only user authorization. Facebook confirmed the app was removed from Business Integrations.
- Long-lived tokens: none were created.
- App secret: never accessed, so no reset was required.
- Temporary token: one token exposed through the debugger URL was revoked as a precaution.

This record contains no token value.

### Server-side eligibility diagnostic (designed for G2)

This is a design for G2. Nothing here is built or run by this spec, and it makes no live call. It replaces the browser debugger and manual PowerShell inspection for tokens that matter. It runs only when the Owner authorizes it.

- Purpose: report token type, validity, expiry, scopes and granular scope target counts, plus the Page discovery checks in "Carried into G2: Page discovery investigation (priority)", without a human handling the token.
- Token source: the token is read from a secret store or environment variable inside the server process. It is never typed or pasted into a browser, never accepted as a request parameter and never passed on a command line.
- Calls: read-only endpoints only: `debug_token` (using an app token), `me/permissions`, and a direct Page lookup. No POST that creates content, no publish or container endpoint.
- Output: a redacted summary only: token type, validity, expiry, scopes, granular scope target counts (a count or "all objects", never IDs) and, optionally, the last four characters.
- Design rules:
  1. No token in a query string that Meta does not require. Use the Authorization header or a POST body where Meta supports it, and verify that support against Meta's pages before relying on it. If Meta requires `input_token` or `access_token` in the query string for a call, the call is made server-to-server and the URL is never logged, never put in an exception message and never shown.
  2. Exception scrubbing: exceptions from the HTTP client are caught at the diagnostic boundary and replaced with a message that carries no URL, header or body.
  3. Log redaction: request URLs, headers and bodies are not logged for these calls, and a redaction filter removes token-like values from any log line the diagnostic can produce.
  4. No echo: the diagnostic never returns the token, the app secret or a raw Meta response.
  5. No persisted raw responses: raw responses stay in memory only and are discarded after the summary is built.
  6. Owner-only endpoint: the diagnostic is reachable only by the authenticated Owner and the actor is passed explicitly to the use case.
  7. Disabled by default: it is switched on only by the Owner for a stated run and switched off afterwards.
  8. No credential appears in browser URLs, logs, exceptions, command history or diagnostic output.
- Testing (G2): unit tests check that the summary builder drops every field not on the allowed list, that exception and log scrubbing remove a planted token-like value, and that the endpoint rejects a non-Owner. These use fake Meta responses, not live calls.
- Authorization: the first live run needs Owner approval before it happens.

### Options for a future production token store

The production token store is not decided here. The choice is left to G2 design. Meta's pages describe how tokens are issued and renewed, but do not mandate a particular store, and the master spec's rule is that secrets stay out of source control. The permitted options to weigh in G2 are:

| Option | Notes |
|---|---|
| Environment configuration on the production host | Set as protected host or service environment variables, kept out of the repository and out of `appsettings` files committed to Git. Simple, but values are readable by anyone with host access, and a renewal needs a restart or a reload. |
| Protected secret store on the production host | For example the Windows Credential Manager or DPAPI-protected storage for the service account, or a vault product the host already uses. Better separation than plain variables, and still outside the repository. |
| Application-layer encrypted storage in the database | Meta tokens are not stored in the database as a result of this spec. If G2 chooses this, it needs encryption at rest with a key held outside the database, a renewal record and an audit trail, and a separate design decision. |

Whichever option G2 chooses must keep the app secret on the server only, because Meta requires the token exchange to run server-side, and must give the Owner a way to revoke access and to reconnect when a token expires. The token expiry and renewal findings above set the renewal needs: a user token lasts about 60 days, and a long-lived Page token has no stated expiry but can be invalidated.

## Decision record

### Facebook Page

- Outcome: Go with conditions. The Owner approved this outcome on 2026-12-13 (see Sign-off). The approval covers technical feasibility and continued design work only. It does not authorize production publishing, Live mode, test posts, uploads or scheduling against Meta. This is a documentation-based outcome. Nothing was published, so no Facebook Page task has been performed or verified against the Owner's Page. Production publishing and Live mode stay disabled until the Owner explicitly approves them.
- Supporting findings:
  - Content types R15 requires (Page posts and photos) are documented as supported through the Page feed and photos endpoints. Facebook Page publishing table, rows "Supported content types" and "Scheduling support", Docs, Confirmed.
  - The permissions for Page posts and Reels (`pages_show_list`, `pages_read_engagement`, `pages_manage_posts`) were granted to a development-mode app with the Owner as administrator, without App Review. Facebook Page table, rows "Required permissions" and "App review or business verification for own accounts"; Run 2026-12-13, step 2. `pages_manage_engagement`, `pages_read_user_engagement` and `publish_video` were not requested, so they are untested.
  - The Page was reachable by direct lookup, but `me/accounts` returned no data, so the documented route of obtaining a Page access token through that list was not observed and the Page tasks the token carries were not read. The cause is not confirmed. Facebook Page table, row "Account type and linkage prerequisites" (Unresolved); Run 2026-12-13, step 3; "Open item: empty `me/accounts` result".
  - Only a USER token was observed. A Page access token was not obtained. Facebook Page table, row "Token types".
  - Whether a post made by a development-mode app is visible to the public is unresolved. Meta states that development-mode data is visible only to role users until the app is Live. Facebook Page table, row "Development-mode publishing to own accounts without app review, and any limit in that mode" (Unresolved).
  - Image format, image size and the number of photos per post are not stated on the Meta pages read. Facebook Page table, rows "Image format", "Image size" and "Image count limit" (all Unresolved).
  - Longer-lived token exchange (step 7) was deferred, so token renewal is documented only. Run 2026-12-13, "Steps not run".
- Conditions and satisfying actions:
  1. Page token route. Condition: a Page access token, or another documented route to publish as the Page, is obtained for the Owner's Page with the tasks CREATE_CONTENT, MANAGE and MODERATE confirmed. Action: G2 carries out "Carried into G2: Page discovery investigation (priority)", which includes the follow-up checks listed under "Open item: empty `me/accounts` result". Any live check needs Owner authorization, the outcome is recorded in a new `### Run YYYY-MM-DD` block, and the Page token row is then updated. Until then the route is unverified and no cause is claimed.
  2. Visibility of development-mode posts. Condition: it is known whether a development-mode post appears publicly. Action: the Owner decides in G2 or G3 whether to run one controlled test post or to consider Live mode. Live mode and production publishing remain disabled until the Owner gives explicit approval.
  3. Permissions beyond the MVP set. Condition: the MVP requests only the permissions that official documentation establishes for single-photo posts (see "Prerequisites and required permissions", part (a)). `pages_manage_engagement` and `pages_read_user_engagement` are listed alongside by the Page posts guide without being established for photo posting, and `publish_video` is for video. These are future-feature items (part (b)), and are requested only if G2 documentation review establishes that the MVP route needs them, or when the matching future feature is authorized. Action: G2 re-reads the Page photos reference and records whether any of them is required. No additional permission is requested and no live check is run without Owner authorization.
  4. Photo constraints. Condition: accepted image formats, size limits and photos per post are known. Action: resolve in G2 design from the Photo reference or by a controlled upload in G3, and record the result.
  5. Token renewal. Condition: the longer-lived token exchange is observed and its server-side handling is designed. Action: run step 7 of the procedure and design handling in G2.
  6. Page prerequisites not visible to the check. Condition: Page Publishing Authorization and any two-factor requirement are confirmed. Action: the Owner confirms them in the Page settings.
- Manual planner path remains the only route: Yes, for now. The Social Content Planner and its manual export path are the only route to Facebook until the conditions above are met and the Owner explicitly approves production publishing.

### Instagram

- Outcome: Go with conditions. The Owner approved this outcome on 2026-12-13 (see Sign-off). The approval covers technical feasibility and continued design work only. It does not authorize production publishing, Live mode, test posts, uploads or scheduling against Meta. Assumed route: Instagram API with Facebook Login (Page-linked), provisional. Production publishing and Live mode stay disabled until the Owner explicitly approves them. Photos, carousels and Reels are all documented as publishable. No container was created and nothing was published, so none has been exercised against the Owner's account.
- Supporting findings:
  - Single images, carousels (up to 20 items) and Reels are documented as supported. Instagram table, rows "Supported content types" and "Carousel and Reel support, with media constraints" (Docs, Confirmed).
  - The Instagram account is professional, linked to the Page and reachable. `instagram_basic` and `instagram_content_publish` were granted to a development-mode app without App Review. Run 2026-12-13, steps 2, 4 and 5; Instagram table, rows "Required permissions", "Account type and linkage prerequisites" and "App review or business verification for own accounts".
  - Live publishing limit: `quota_total` 100 over 86400 seconds, `quota_usage` 0. Meta's guide says 100 and three other Meta pages say 50, so the figure is resolved for this account only and could change. Run 2026-12-13, step 6; Instagram table, row "Rate limits".
  - Images must be JPEG, at most 8 MB, with an aspect ratio between 4:5 and 1.91:1. Instagram table, rows "Image format" and "Image size" (Docs, Confirmed).
  - A public image URL is required for images and there is no local image upload. Instagram table, row "Public image URL requirement" (Docs, Confirmed).
  - No native scheduling parameter is documented on the current reference pages. Scheduling would be done by the application. Containers expire after 24 hours. Instagram table, row "Scheduling support" (Unresolved).
  - Meta's pages disagree on whether a User token or a Page token is used on the Facebook Login route (Conflict). A USER token worked for read-only calls, which does not settle publishing. Instagram table, row "Token types"; Run 2026-12-13, step 1.
  - Business versus Creator account type was not verified. Run 2026-12-13, "Prerequisite gaps".
  - Whether a development-mode Instagram post is visible to the public is unresolved. Instagram table, row "Development-mode publishing to own accounts without app review, and any limit in that mode" (Unresolved).
  - `ads_management` and `ads_read` were not requested. Meta lists them as needed when the Page role is held through Business Manager, and the Page is managed through a business portfolio. Run 2026-12-13, step 2.
  - Longer-lived token exchange (step 7) was deferred. Run 2026-12-13, "Steps not run".
- Conditions and satisfying actions:
  1. Publishing limit. Condition: the application does not hard-code 50 or 100. Action: G2 and G3 design reads `content_publishing_limit` at run time and treats the value as account-specific and changeable.
  2. Image preparation. Condition: every Instagram image is a standard JPEG (not MPO or JPS) of at most 8 MB, with an aspect ratio between 4:5 and 1.91:1 and a width of 320 to 1440 pixels. Action: G2 approved-media preparation produces and checks this format.
  3. Public image URL. Condition: Meta can fetch each image from a public URL at publish time while private files stay private. Action: G2 designs a narrowly scoped, time-limited delivery URL for only the approved asset, as R15 requires. The design is not decided here.
  4. Scheduling. Condition: no native scheduling is assumed. Action: G2 designs application-side scheduling that creates the container close to the slot, and G3 confirms behaviour. Native scheduling support stays unresolved until a Meta page or a controlled test states it.
  5. Token type. Condition: the token type accepted for publishing is known. Action: settle it in G2 design or G3 by a controlled publish that the Owner has approved. Until then the Facebook User token is the working assumption, and the route (Facebook Login or Instagram Login) is not final.
  6. Account type. Condition: the account is confirmed as Business or Creator. Action: the Owner checks Settings, then Account type and tools, in the Instagram app.
  7. Visibility of development-mode posts. Condition: it is known whether a development-mode post appears publicly. Action: the Owner decides in G2 or G3 whether to run one controlled test post or to consider Live mode. Live mode and production publishing remain disabled until the Owner gives explicit approval.
  8. Business portfolio permissions. Condition: `ads_management` and `ads_read` are conditional, not established, for the MVP (Meta lists them when the Page role is held through Business Manager). It is known whether they apply. Action: G2 determines this from documentation and the Page discovery investigation first. A live request for them happens only with Owner authorization, and they are otherwise future-feature items.
  9. Token renewal and Page prerequisites. Condition: the longer-lived token exchange is observed, and Page Publishing Authorization and any two-factor requirement are confirmed. Action: step 7 is run only with Owner authorization (or through the server-side diagnostic design), and the Owner confirms the Page settings.
  10. Page link. Condition: the Facebook Login route depends on the Page link, so the Page-side open item (empty `me/accounts`) is checked for effects on Instagram publishing. Action: confirm during the Page discovery investigation carried into G2, which includes the follow-up checks listed under "Open item: empty `me/accounts` result".
- Manual planner path remains the only route: Yes, for now. The Social Content Planner and its manual export path are the only route to Instagram until the conditions above are met and the Owner explicitly approves production publishing.

### Effect on G2

This block states what the findings mean for G2 design. It decides nothing that the findings leave open, and it enables no publishing. Production publishing and Live mode remain disabled until the Owner gives explicit approval.

- Approval snapshots. The two platforms accept different media and text, so an approval snapshot must be per platform. For Instagram it must record the exact prepared JPEG (or video) that was approved, not the original photo. For Facebook it must record the approved image and caption. The snapshot is what gets published, so a later edit to the planner item must not change what a scheduled publish sends. Instagram carousel children cannot carry their own captions and images are cropped to the first item's aspect ratio (Instagram table, row "Image count limit"), so the snapshot of a carousel records one caption and the ordered children.
- Scheduling, Instagram. No native schedule parameter is documented (Instagram table, row "Scheduling support", Unresolved), and containers expire after 24 hours. G2 designs application-side scheduling: the application holds the approved snapshot and the chosen time, creates the container shortly before the slot, and publishes after the container is ready. This needs a component that runs on the server at the chosen time and survives a restart. A container created too early expires and must be re-created. G3 confirms the behaviour.
- Scheduling, Facebook. Meta documents native scheduling for Page feed posts (`published=false` with `scheduled_publish_time`, 10 minutes to 30 days ahead), for Page photos and for Reels (more than 10 minutes and within 29 days ahead) (Facebook Page table, row "Scheduling support", Docs, Confirmed). G2 may let Facebook use native scheduling and keep application-side scheduling for Instagram. The cost is two scheduling paths with different cancel and edit behaviour. Using application-side scheduling for both is the alternative, with one path and a Facebook post that depends on the application running at the slot. The choice is for G2 design. Native scheduling was not exercised because it creates content.
- Approved-media preparation. Instagram images must be standard JPEG, at most 8 MB, aspect ratio 4:5 to 1.91:1, width 320 to 1440 pixels (Instagram table, rows "Image format" and "Image size"). G2 prepares and validates a JPEG for each approved Instagram image before it can be scheduled, and rejects approval when preparation fails. Facebook image format, size and count limits are Unresolved, so G2 must resolve them from Meta's Photo reference or defer them to a controlled upload in G3. Reel and video constraints are listed in the capability tables and apply to any video the planner ever accepts.
- Media delivery, Instagram. A public URL is required for images and there is no local image upload (Instagram table, row "Public image URL requirement", Confirmed). Meta fetches the `image_url` value when the container is created, and the guide says the file must be on a publicly accessible server at the time of the publish attempt. So Instagram image publishing requires a time-limited public media URL. A resumable upload exists for videos only.
- Media delivery, Facebook. The Page photos endpoint accepts either a `url` or a file attachment, and Reels accept a local file upload as well as a hosted file (Facebook Page table, row "Public image URL requirement", Confirmed). Facebook publishing therefore does not need a public URL if the application uploads the file bytes itself. Meta's fetch conditions for the photo `url` value are not stated and stay open for G3.
- Effect on the private file store. The planner's files are in a private store, and R15 requires a narrowly scoped, time-limited delivery URL when a connector needs fetchable media. The findings imply the following for G2 design, without choosing a mechanism:
  - The private store stays private. The public URL serves only the prepared copy of one approved asset, not the original and not any listing.
  - The URL is unguessable and expires. The window must cover Meta's fetch at container creation and any retry or status check that needs the file again, and then close. A URL that lives for the 24 hours a container lives is the upper bound that makes sense, and a shorter window is preferable if retries are re-created.
  - The URL must be reachable from the internet, so the production host needs a public route for this path only, with no authentication on it and no other file reachable through it. Exposing a public route from the application host is a security change that needs Owner approval in G2.
  - The URL is revoked or lets expire when the publish succeeds, fails permanently or the item is cancelled.
  - A public URL is not needed for Facebook if G2 chooses direct upload, so the exposure can be limited to Instagram.
- Page-token route. G2 cannot design Facebook publishing around a Page access token until the empty `me/accounts` result is explained, because that is the documented route to a Page token (see "Open item: empty `me/accounts` result"). Instagram publishing on the Facebook Login route depends on the Page link, so the same item bears on it.
- Route choice. The Instagram Facebook Login route is provisional. G2 confirms it, or switches to the Instagram Login route, once the token type accepted for publishing is known. The route changes the host, permission names, token type and renewal.

### Effect on G3

This block states what the findings mean for G3 design and implementation. It does not authorize any publish test.

- Content types per platform.
  - Facebook Page: text and link posts, photo posts and Reels are documented. Video posts use a separate API. A multi-photo Facebook post is not confirmed on the pages read (Unresolved), so G3 lists single-photo Facebook posts only until it is confirmed.
  - Instagram: single images, carousels (up to 20 items), Reels and Stories are documented. R15 lists photos, carousels and Reels, and the documentation does not rule out any of them. Whether each works for the Owner's account in development mode has not been exercised. G3 should enable them one at a time, each after one Owner-approved controlled test.
- Partial success. A single approved item that targets both platforms is two independent publishes, and one can succeed while the other fails. G3 records the outcome per platform and per item, and never reports one combined success. An Instagram carousel is several child containers plus one parent, so a failure can leave child containers created and nothing published. G3 reports the item as failed on that platform and shows the other platform's state separately. A failure must not roll back a publish that already succeeded on the other platform.
- Duplicate-post risk on retry. A publish call that times out or returns an error after Meta accepted it can leave a live post, so a blind retry can post twice. The documentation read does not describe an idempotency key for the Instagram `media_publish` call or for the Page feed call, so G3 must not assume one.
  - Instagram: creating a container publishes nothing, so a retry of container creation is safe apart from the 400-container daily limit. A retry of `media_publish` is not safe by default. Before retrying, G3 checks whether the container was already published (for example by reading the container status and the account's recent media), and records the returned media ID the moment it is received.
  - Facebook: a retry of a feed, photo or Reel publish is not safe by default. Before retrying, G3 reads the Page's recent posts and matches the post to the item. Native scheduled posts can also be duplicated if the schedule call is retried, so G3 checks the Page's scheduled posts before it retries.
  - The reconciliation read needs a way to match a post to its item. G3 should store the Meta post or container ID against the item as soon as it is returned, and treat an item with no returned ID and an uncertain outcome as "unknown, needs reconciliation" rather than failed.
  - These approaches are derived from how the endpoints are documented. They were not tested because the check publishes nothing.
- Instagram container expiry and status. A container expires 24 hours after creation, and an expired container cannot be published. Video containers are processed asynchronously, so G3 polls the container status until it is ready before calling `media_publish`, with a bounded number of polls and an overall timeout. Image containers should also have their status read before publishing. A container that reaches an error or expired state is discarded and re-created from the approved snapshot, which needs a new public URL window.
- Live quota read. G3 reads `content_publishing_limit` for the account before creating a container and treats the returned `quota_usage` and `quota_total` as the source of truth. The observed value for this account on 2026-12-13 was 100 over 86400 seconds (Run 2026-12-13, step 6), while three Meta pages say 50, so neither number is hard-coded. The 400-container daily limit and the call-volume limits were not observed and G3 handles a rate-limit response by backing off, not by retrying in a loop. Meta recommends that an application enforce the Reels publishing limit itself when it lets users schedule (Facebook Page table, row "Scheduling support"), so G3 reads the live usage for Facebook too where Meta exposes it, and otherwise counts its own API-published Reels in a rolling 24 hours (limit of 30 documented).
- Page Publishing Authorization. If the Page requires it, Instagram publishing fails until it is completed, and Meta says a Page can begin requiring it later. G3 must report this failure in plain terms so the Owner knows the action.
- Failure reporting. Error text from Meta is shown to the Owner without tokens or internal identifiers beyond what the Owner needs, and the application logs no token.

### Token handling

- Token types and expiry observed or documented.
  - The check used a USER access token. Meta reported its expiry as 2026-12-13 17:00 UTC, which was within hours of issue, so it was a short-lived token (Run 2026-12-13, step 1). Meta reported a separate data access expiry of 2027-03-13 15:11:44 UTC. That is the date Meta says the app's access to the user's data expires, not the token lifetime, and G2 treats the two as different things.
  - Documented lifetimes: short-lived user tokens about one to two hours, long-lived user tokens about 60 days, and a long-lived Page token generated from a long-lived user token with no expiry date (but it can be invalidated). System user tokens carry an expiration chosen at creation. Instagram Login tokens last 60 days and can be refreshed if valid and at least 24 hours old. Meta says lifetimes can change without notice (both Token expiry rows, Docs).
  - Not observed: the longer-lived exchange (step 7 was deferred), a Page access token, and any refresh. Their behaviour for this Owner's accounts is documented only.
- Renewal. Exchanging a short-lived token for a long-lived token needs the app secret, so it must run on the server. An expired token cannot be exchanged. A production design therefore cannot rely on the Owner pasting a short-lived token each time. It needs a one-time connect step that performs the exchange server-side, stores the resulting long-lived token, and records its expiry date. On the Instagram Login route the stored token is refreshed before day 60. On the Facebook Login route a 60-day user token expires and requires the Owner to reconnect, unless a long-lived Page token with no expiry is obtained, which depends on the unresolved Page token route.
- Production token store. Not decided here. The options are environment configuration on the production host, a protected secret store on the host, or application-layer encrypted storage in the database. They are listed with their trade-offs under "Options for a future production token store" and are left to G2 design. No Meta token is stored in the database as a result of this spec.
- Owner action when a token expires or is invalidated.
  1. The application must detect it and show the Owner a clear "Meta connection needs renewal" state. Publishing for that platform stops, and queued items are held and not dropped.
  2. The Owner reconnects through the application's connect step, which repeats the Meta login and permission approval for the Owner's Page and Instagram account.
  3. The application then re-validates the connection and resumes held items only after the Owner confirms, because an item whose slot has passed must not publish unexpectedly late.
  4. The Owner can still post manually from the planner's export path while the connection is down.
  5. If a token may have been exposed, the Owner revokes it as described under "Revocation steps for check-only tokens" and then reconnects.
  An advance warning before a 60-day expiry is desirable and is a G2 design choice. A token can also be invalidated early (for example by a password change or a removed app), so the application must handle an invalid-token response at any time and not only at the stored expiry date.
- The app secret stays on the server only and is never sent to a browser or mobile client.

### Proposed master spec changes

This is a list of changes the findings justify. It is a proposal only. `Steering/Penguin-Plank-Kiro-Spec.md` is not edited by this spec and the G1 checkbox is not changed here. Items 1 to 8 and 10 are for the Owner to accept, change or reject. Item 9 records the Owner's separate authorization to mark G1 complete.

1. R15, Instagram media: state that Instagram image publishing requires a public image URL and a standard JPEG at most 8 MB, so the time-limited delivery URL requirement applies to Instagram images and is not conditional.
2. R15, scheduling: state that Instagram has no documented native scheduling, so scheduled Instagram posts are scheduled by the application. Allow Facebook scheduling to use native scheduling or application-side scheduling, as G2 decides.
3. R15, Instagram targets: keep photos, carousels and Reels as targets, and note that each is enabled only after an Owner-approved controlled test in G3.
4. R15 or G3, retries: add that a publish call is never retried blindly. The outcome of an uncertain publish is reconciled against the platform before a retry, and the result is reported per platform.
5. R15 or G3, limits: add that the publishing limit is read from the platform at run time and is not hard-coded, because Meta's documentation gives 100 and 50 for Instagram and the account showed 100.
6. R15 or G2, tokens: add that the application needs a server-side connect and renewal flow, that token expiry puts the platform in a "needs renewal" state, and that the Owner reconnects. Name the token store as a G2 design decision.
7. Phase G, G2: add a task to decide whether Live mode is needed for public visibility of posts, with explicit Owner approval, and add a task to resolve the Page token route before Facebook publishing is designed.
8. Phase G, G3: add a task for one controlled test post per content type, approved by the Owner before it runs, and a task to confirm the token type accepted for Instagram publishing.
9. Phase G, G1: mark G1 complete. The Owner has separately authorized this, with this document as the evidence (Owner decision Go with conditions, 2026-12-13). G2 and G3 carry the unresolved conditions listed in "Conditions carried into G2/G3", each with its acceptance criterion. The master spec edit is made in the same pull request, not by this document.
10. Phase G, G2 and G3: add the "Conditions carried into G2/G3" table, the "Carried into G2: Page discovery investigation (priority)" items and the "Server-side eligibility diagnostic (designed for G2)" as G2 and G3 inputs. State that no live Meta call, test post, upload, scheduling or Live mode change happens without a separate Owner authorization.

### Open questions

Each question names the phase that resolves it. None of them is answered by this document.

| # | Question | Why it matters | Resolved in |
|---|---|---|---|
| 1 | What causes `me/accounts` to return no data for the Owner's USER token, when the Page and the linked Instagram account are reachable by direct lookup? Candidates (`business_management`, portfolio-held Page access, Page not granted in the login dialog, Page migration) are untested. | It decides whether a Page access token can be obtained, and so whether the Facebook publishing route works. | G2, through "Carried into G2: Page discovery investigation (priority)", recorded before G2 design relies on a Page token. The granular scopes seen in the existing run weaken the login-selection hypothesis but do not settle the cause. |
| 2 | Are posts made by a development-mode app visible to the public, or only to role users? | If only role users see them, development mode is not enough to publish to followers. | G2 design for the decision, and G3 for a single Owner-approved controlled test. |
| 3 | Is the Instagram account Business or Creator? | Meta lists Business and Creator as professional account types, and the check could not tell which. | Owner confirms in the Instagram app before G2. |
| 4 | Does the Page require Page Publishing Authorization or a two-factor requirement? | If it does, Instagram publishing fails until it is completed. It is not visible to a read-only check. | Owner confirms in the Page settings before G3. |
| 5 | Which token type does Instagram publishing accept on the Facebook Login route, a User token or a Page token? Meta's pages disagree. | It decides what the application stores and how it renews. | G2 design, confirmed by a controlled publish in G3. |
| 6 | Are `ads_management` or `ads_read` needed because the Page is held through a business portfolio? | Meta lists them for users holding the Page role through Business Manager. They were not requested. | G2 documentation review and the Page discovery investigation. A live token check happens only with Owner authorization. |
| 7 | Are `pages_manage_engagement`, `pages_read_user_engagement` and `publish_video` grantable without App Review? | They are listed for Page posts and video but are not established for single-photo posting. They are future-feature permissions and were not requested. | G2 documentation review decides whether the MVP route needs any of them. Otherwise they wait for the matching future feature, with Owner authorization before any live request. |
| 8 | Can a longer-lived token be obtained for the Owner's accounts, and what is its real lifetime? | It sets the renewal design and the Owner's reconnect frequency. Step 7 was deferred. | Step 7 of the procedure, run before G2 design. |
| 9 | Does Meta offer server-side scheduling for Instagram, and does native Facebook scheduling work for the Owner's Page in development mode? | It decides how much scheduling the application must do. | G2 design (assume application-side for Instagram), confirmed in G3. |
| 10 | What are the accepted Facebook image formats, size limit and photos per post, and does Meta fetch a photo `url` without authentication? | They set Facebook media preparation. | G2 design from Meta's references, or G3 by a controlled upload. |
| 11 | Which Meta page is correct on the Instagram publishing limit, 100 or 50, and does the 400-container limit apply as documented? | The live value was 100, but Meta's pages disagree and the value can change. | G3, by reading `content_publishing_limit` at run time. |
| 12 | Which Instagram route is final, Facebook Login or Instagram Login? | It changes the host, permissions, token type and renewal. | G2 design, after questions 1 and 5. |
| 13 | Is Live mode acceptable, and when? | Live mode and production publishing are disabled. Moving the app to Live mode is an Owner decision and changes who can see posts. | Owner decision in G2 or G3, with explicit approval before any production publishing. |
| 14 | Where is the production token store? | It decides how tokens are protected and renewed. | G2 design. |

### Carried into G2: Page discovery investigation (priority)

The Facebook Page was reachable by direct lookup, but `me/accounts` returned no data (cause UNCONFIRMED, see "Open item: empty `me/accounts` result"). G2 evaluates the following, in this priority, before Facebook publishing is designed around a Page token:

1. `business_management` permission: whether adding it changes the `me/accounts` result (candidate 1).
2. Business portfolio `owned_pages` and `client_pages`: which list, if either, contains the Penguin Plank Page (candidate 2).
3. Direct Page ID lookup and Page token acquisition: whether a Page access token, and the tasks it carries, can be obtained for a known Page ID without `me/accounts`.
4. Direct versus portfolio-managed Page access: whether the Owner holds a direct Page role or access only through the portfolio, and what each means for token acquisition.
5. Configured Page ID: whether a configured Page ID can safely avoid dependence on Page enumeration, with the token and tasks still verified before any publish.

No additional permissions are requested and no live API checks are run without Owner authorization. The evidence from the existing run (granular scopes "Applies to all objects") is recorded under "Additional evidence from the existing run (not a new API check)".

### Conditions carried into G2/G3

This table carries every unresolved condition from the Decision record (Facebook Page conditions F1 to F6 and Instagram conditions I1 to I10 are the numbered conditions in each Decision record block, in order) and every open question (Q1 to Q14) into G2 or G3. Acceptance criteria are written to be testable or measurable. Every row that touches Meta needs Owner approval before any live call. Nothing here authorizes production publishing, Live mode, test posts, uploads or scheduling.

| Condition | Carried into | Acceptance criterion | Authorization needed |
|---|---|---|---|
| F1, Q1. Page token route and the empty `me/accounts` result | G2 | The G2 design record names the confirmed cause, or states that the cause stays unconfirmed and designs a route that does not need `me/accounts` (configured Page ID with verified token and tasks). The record shows each of the five "Page discovery investigation" items as done, ruled out or not run with a reason. | Owner approval before any live API call or new permission request |
| F2, I7, Q2, Q13. Visibility of development-mode posts, and whether Live mode is acceptable | G2 (decision), G3 (test) | The design states whether Live mode is needed. When the Owner approves one controlled test post, the result records whether a non-role user can see it. The design contains no automatic switch to Live mode. | Owner approval before any test post and before any Live mode change |
| F3, Q7. Permissions beyond the MVP set (`pages_manage_engagement`, `pages_read_user_engagement`, `publish_video`) | G2 | The G2 design lists the permissions requested for the MVP, each marked established-required with a Meta source, and lists every other permission as a future feature. No MVP request includes a permission marked only "listed alongside". | Owner approval before any live permission request |
| F4, Q10. Facebook photo constraints (format, size, photos per post, fetch conditions for `url`) | G2 (documentation), G3 (controlled upload if needed) | The G2 design states the accepted formats, size limit and photo count with a Meta source, or marks each as unresolved with the G3 controlled upload that resolves it. Approved-media preparation rejects an image that violates a recorded limit. | Owner approval before any upload |
| F5, I9, Q8. Token renewal and longer-lived token | G2 | The G2 design states the server-side exchange and renewal flow, the stored expiry date, and the "needs renewal" state. The observed lifetime is recorded from an Owner-authorized exchange or the design marks it as documented only. | Owner approval before the exchange is run, and before any app secret is handled |
| F6, I9, Q4. Page Publishing Authorization and two-factor requirement | G3 (Owner confirmation before) | The Owner confirms both settings in the Page settings and the confirmation is recorded without secrets. The application shows a plain-language message when publishing fails for this reason. | Owner action only. No Meta call |
| I1, Q11. Publishing limit (100 versus 50, 400 containers) | G3 | The application reads `content_publishing_limit` before each container creation. A test with a fake endpoint returning 50 and one returning 100 shows no hard-coded figure and no publish when `quota_usage` has reached `quota_total`. | Owner approval before any live read |
| I2. Instagram image preparation | G2 | A unit test shows that an image outside standard JPEG, 8 MB, 4:5 to 1.91:1 aspect ratio or 320 to 1440 pixels width fails approval, and an image inside the limits is accepted. | None for unit tests. Owner approval before any upload |
| I3. Public image URL for Instagram | G2 (design), G3 (verify) | The design states a time-limited, unguessable URL for one prepared asset only. A test shows that the URL expires, serves no other file and exposes no listing. | Owner approval before the production host exposes any public route |
| I4, Q9. Scheduling (Instagram application-side, Facebook native or application-side) | G2 (design), G3 (confirm) | The design states the scheduler for each platform and survives a restart in a test. An Instagram container is created within a stated window before the slot and never earlier than 24 hours before publish. A cancelled item is not published. | Owner approval before any scheduling call to Meta |
| I5, Q5. Token type accepted for Instagram publishing | G2 (design), G3 (confirm) | The design names the token type used and the fallback. G3 records which token type a controlled publish accepted. Until then the Facebook User token is the working assumption. | Owner approval before the controlled publish |
| I6, Q3. Business versus Creator account type | G2 | The Owner records the account type from the Instagram app before G2 design is approved. | Owner action only. No Meta call |
| I8, Q6. `ads_management` or `ads_read` for a portfolio-held Page role | G2 | The G2 design states whether they are required, with a Meta source or the result of an Owner-authorized check. If not shown to be required they stay future features. | Owner approval before any live permission request |
| I10, Q12. Page link effect on Instagram publishing, and final Instagram route | G2 | The G2 design confirms the Facebook Login route or switches to the Instagram Login route, and states the host, permission names, token type and renewal for the chosen route. | Owner approval before any live call |
| Q14. Production token store | G2 | The G2 design selects one option from the token store table with the revocation and reconnect procedure. No Meta token is stored in source control, configuration files in Git or logs, and a test checks that log output for a token-like value is redacted. | None for design. Owner approval before real tokens are stored |
| Server-side eligibility diagnostic | G2 | The diagnostic meets all design rules in its subsection. Tests with fake Meta responses show that the summary contains no field outside the allowed list, that a planted token-like value is absent from the output, logs and exception text, and that a non-Owner caller is rejected. It is disabled by default. | Owner approval before the first live run |
| Controlled test per content type (Instagram photos, carousels, Reels, Facebook photos, Reels) | G3 | Each content type is enabled only after one Owner-approved controlled test whose per-platform outcome is recorded. No type is enabled without that record. | Owner approval before each test |
| Duplicate-post risk on retry and partial success | G3 | A test with a fake platform shows that an uncertain publish is reconciled before any retry, that the returned post or container ID is stored on receipt, and that the result is recorded per platform. | None for fake-platform tests. Owner approval before any live reconciliation read |

### Sign-off

- Date written: 2026-12-13
- Owner decision: Go with conditions, for both the Facebook Page and Instagram.
- Date of decision: 2026-12-13
- Scope of the approval: the approval covers technical feasibility and continued design work (G2 and G3 design under the conditions in "Conditions carried into G2/G3"). It does NOT authorize production publishing, Live mode, test posts, uploads or scheduling against Meta. Each of those needs a separate, explicit Owner approval before it happens.
- Checking G1 in the master spec is a separate Owner decision. The Owner has now authorized it. The master spec update is made in the same pull request, and this document only records the authorization. This spec does not edit `Steering/Penguin-Plank-Kiro-Spec.md`.
