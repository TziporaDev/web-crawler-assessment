# Test catalog – edge cases and where they are tested

Run all automated tests: `dotnet test` (unit + integration; SQLite in-memory for the database tests; the API and the worker run in memory with `WebApplicationFactory`, without Kafka).
UI end to end (with the system running): `node web/e2e/ui-check.mjs`.

Legend: ✅ automated test · 🖐 verified by hand in Docker (real SQL Server, Kafka, browser)

## 1. Request validation (API)

| Edge case | Expected | Test |
|---|---|---|
| No URL / empty / spaces | 400 | ✅ `CrawlRequestValidatorTests.Rejects_a_url_that_is_not_absolute_http` (null, " ") |
| Relative or schemeless URL (`/about`, `example.com`) | 400 | ✅ same test |
| Non-http scheme (`ftp:`, `mailto:`) | 400 | ✅ same test |
| URL longer than 2,048 characters (also after normalization) | 400 | ✅ `Rejects_a_url_longer_than_the_limit`, `Rejects_a_url_that_is_too_long_after_normalization` |
| maxDepth missing | default 2 | ✅ `Uses_the_default_depth_when_the_request_has_none` |
| maxDepth 0 and 5 (the limits) | accepted | ✅ `Accepts_the_depth_limits` |
| maxDepth -1 or 6 | 400 | ✅ `Rejects_a_depth_outside_the_limits` |
| SSRF: localhost, 127.x, `127.1`, `2130706433`, `0x7f000001`, 0.0.0.0, 10.x, 172.16–31.x, 192.168.x, 169.254.169.254, `::1`, IPv4-mapped IPv6, fd00::, fe80:: | 400 | ✅ `Rejects_internal_addresses` (17 cases) |
| Public addresses next to the private ranges (172.15.x, 172.32.x, `localhost.example.com`, public IPv6) | accepted | ✅ `Accepts_public_addresses` |
| Invalid request | nothing is saved | ✅ `JobServiceTests.Invalid_request_saves_nothing` |
| Job id that is not a GUID | 400 ProblemDetails | ✅ `ApiTests.A_job_id_that_is_not_a_guid_returns_400` |
| Unknown job id | 404 ProblemDetails with jobId and traceId | ✅ `ApiTests.An_unknown_job_id_returns_404_with_the_job_id_and_a_trace_id`, `The_tree_of_an_unknown_job_returns_404_too`, `JobServiceTests.Get_of_an_unknown_job_throws` |
| Valid POST | 202, `Location` header, `{ jobId }`; the new job is Pending | ✅ `ApiTests.Post_a_valid_job_returns_202_with_a_location_and_the_job_id` |
| Invalid body (bad URL, localhost, depth 99, `{}`) | 400 ProblemDetails with a message and a traceId | ✅ `ApiTests.Post_an_invalid_body_returns_400_with_problem_details_and_a_trace_id` (4 cases) |
| Body that is not JSON | 400, no .NET type names, no stack trace | ✅ `ApiTests.Post_a_body_that_is_not_json_returns_400_without_internal_details` |

## 2. Jobs, outbox and history

| Edge case | Expected | Test |
|---|---|---|
| Create a job | Pending job + outbox row in one transaction | ✅ `Create_saves_a_pending_job_and_its_message` |
| Same URL submitted twice | two independent jobs | ✅ `Same_url_twice_creates_two_jobs` |
| Kafka down when a job is created | message stays unsent and is retried | ✅ `OutboxPublisherTests.Failed_message_stays_unsent_and_is_retried` · 🖐 Kafka stopped |
| One bad outbox message | doesn't block the others | ✅ `One_bad_message_does_not_block_the_others` |
| A sent message | is not sent again | ✅ `Does_not_send_a_sent_message_again` |
| Outbox order | oldest first | ✅ `Sends_the_oldest_messages_first` |
| History order | most recent first, stable order for equal timestamps | ✅ `History_is_paged_with_the_most_recent_first` |
| History without pageSize | 20 per page | ✅ `History_uses_the_default_page_size` |
| Fewer jobs than a page | returns what exists | ✅ `History_is_paged_with_the_most_recent_first` (5 jobs) |
| page 0 / -1, page too large (overflow), pageSize 0 / 101 | 400 | ✅ `History_rejects_bad_paging` |
| Status of a new job | no statistics yet | ✅ `Get_of_a_new_job_has_no_statistics_yet` |
| Status of a finished job | statistics (crawled, failed, average ratio, duration) | ✅ `Get_returns_the_statistics_of_a_finished_job` |
| Tree of a Pending job | only the start URL | ✅ `Tree_of_a_pending_job_is_only_the_start_url` |

## 3. URL normalization and links

| Edge case | Expected | Test |
|---|---|---|
| Relative links (`/a`, `../b`, `c`, `?page=2`) | resolved against the page URL | ✅ `UrlNormalizerTests.Resolves_relative_links` |
| Protocol-relative `//other.com/x` | page scheme | ✅ same test |
| Fragment `#team` | removed | ✅ `Resolves_relative_links`, `Normalizes_absolute_urls` |
| Trailing slash, host case, default ports 80/443 | normalized; non-default port kept | ✅ `Normalizes_absolute_urls` |
| Query string | kept | ✅ `Normalizes_absolute_urls`, `LinkExtractorTests.Different_queries_and_path_case_are_different_links` |
| `mailto:`, `tel:`, `javascript:`, `ftp:`, `http://` | ignored | ✅ `Rejects_non_http_links` |
| Every row of the design table (DESIGN.md 7c) | as documented | ✅ `Follows_the_design_table` |
| Same link twice on one page | counted once | ✅ `Same_link_twice_on_a_page_is_returned_once`, `DomainLinkRatioTests.Duplicate_and_ignored_links_do_not_change_the_ratio` |
| `<base href>` | used for relative links | ✅ `Uses_the_base_element_for_relative_links` |
| `<a>` without href | ignored | ✅ `Ignores_non_http_links_and_anchors_without_href` |

## 4. Domain Link Ratio

| Edge case | Expected | Test |
|---|---|---|
| Internal / all | e.g. 2 of 4 = 0.5 | ✅ `Divides_internal_links_by_all_links` |
| Page with zero links | 0 | ✅ `Page_without_links_has_ratio_zero` |
| `www.` vs no `www.` | different hosts | ✅ `Www_is_a_different_host` |

## 5. Crawling (integration: real crawl engine + repositories + SQLite + local HTML site)

| Edge case | Expected | Test |
|---|---|---|
| Full crawl of the fixture site | right pages, edges and ratios | ✅ `CrawlEngineTests.Crawls_the_site_and_saves_pages_edges_and_ratios` |
| Same URL linked from many pages; external pages | fetched once; external never fetched | ✅ `Every_url_is_fetched_once_and_external_pages_never` |
| Cycle A → B → A | stored as an edge, not crawled again | ✅ `Crawls_the_site...`, `TreeBuilderTests.Builds_the_design_example_with_a_cycle` |
| maxDepth 0 | only the start page | ✅ `Depth_zero_crawls_only_the_start_page` |
| Page limit reached | stops, `limitReached = true` | ✅ `Stops_at_the_page_limit`, `A_site_with_one_page_more_than_the_limit_stops_with_limit_reached` · 🖐 iana.org stopped at 200 |
| A site with exactly the page limit | finishes, `limitReached = false` | ✅ `A_site_with_exactly_the_page_limit_finishes_without_limit_reached` |
| Job time limit (10 minutes) | job Failed with "Job time limit reached", pages saved so far are kept | ✅ `The_job_time_limit_fails_the_job_and_keeps_the_pages_saved_so_far` (a fake clock moves 11 minutes) |
| Finished job | `CreatedAt`, `StartedAt`, `CompletedAt` set, in UTC and in order | ✅ `A_finished_job_has_created_started_and_completed_times_in_order` |
| Unreachable start page | job Failed with a reason | ✅ `Unreachable_start_page_fails_the_job` |
| Start page is not HTML | Completed, ratio 0 | ✅ `Start_page_that_is_not_html_completes_with_ratio_zero` |
| Start page redirects to another host (`www.`) | allowed, final host used | ✅ `Start_page_can_redirect_to_another_host` |
| Redirect to an already crawled page | not crawled again | ✅ `Redirect_to_a_crawled_page_is_not_crawled_again` |
| Link longer than the column | counted in the ratio, not stored | ✅ `A_link_that_does_not_fit_in_the_column_is_counted_but_not_stored` |
| Long error / failure reason | cut to the column size | ✅ `A_long_error_message_is_cut_to_the_column_size`, `A_long_failure_reason_is_cut_to_the_column_size` |
| Start page redirects to a URL that is too long | job Failed with a reason | ✅ `A_start_page_that_redirects_to_a_url_that_does_not_fit_fails_the_job_with_a_reason` |
| Page linked from two pages | one child in the tree, two outgoing links | ✅ `TreeBuilderTests.Page_linked_from_two_pages_is_one_child_and_two_outgoing_links` |
| Tree order | children by page id (stable) | ✅ `Children_are_ordered_by_page_id` |

## 6. HTTP fetching, retries and SSRF

| Edge case | Expected | Test |
|---|---|---|
| 503, 429 | retried | ✅ `HttpPageFetcherTests.Retries_transient_errors` |
| Transient error that never recovers | gives up after the retries | ✅ `Gives_up_after_the_retries` |
| HTTP timeout | retried; the second attempt can succeed | ✅ `A_timeout_is_retried_and_the_second_attempt_can_succeed` |
| Server that never answers | transient error "timed out after N seconds" after the retries | ✅ `A_server_that_never_answers_gives_a_transient_error_after_the_retries` |
| 404, 403 | not retried | ✅ `Does_not_retry_permanent_errors` |
| Redirect | followed, final URL returned | ✅ `Follows_a_redirect_and_returns_the_final_url` |
| Redirect to another host | only for the start page | ✅ `Redirect_to_another_host_is_allowed_only_without_an_allowed_host` |
| Redirect loop, redirect to `ftp:` | rejected | ✅ `Rejects_bad_redirects` |
| PDF / XHTML | only HTML accepted (XHTML counts) | ✅ `Accepts_only_html` |
| `image/png` | not HTML, not retried | ✅ `An_image_is_not_html` |
| No `Content-Type` header | not HTML | ✅ `A_response_without_a_content_type_is_not_html` |
| Page over 2 MB | rejected | ✅ `Rejects_a_page_that_is_too_large` |
| Host that resolves to a private address | blocked before connecting | ✅ `Blocks_a_host_that_resolves_to_a_private_address` |
| Redirect to a private address | blocked | ✅ `Blocks_a_redirect_to_a_private_address` |

## 7. Kafka messages: idempotency, lease, retries, DLQ

| Edge case | Expected | Test |
|---|---|---|
| Same message delivered twice | crawled once | ✅ `CrawlJobHandlerTests.Same_message_twice_is_crawled_once` |
| Redelivery while another worker holds the lease, and that worker is dead | waits for the lease, then finishes the job | ✅ `Waits_for_the_lease_of_a_dead_worker_and_then_finishes_its_job` · 🖐 worker killed mid-job |
| Worker lost its lease | can't change the job | ✅ `CrawlEngineTests.A_worker_that_lost_its_lease_cannot_change_the_job` |
| Crash in the middle (after 0–4 pages), then a second run | same rows as one clean run, no duplicates | ✅ `Crash_and_second_run_give_the_same_result_as_one_clean_run` (5 cases) |
| Saving the same page visit twice | no new rows | ✅ `Saving_the_same_visit_twice_adds_no_rows`, `PageRepositoryTests.Saving_the_same_visit_twice_changes_nothing` |
| Processing keeps failing | retried, then DLQ + job Failed | ✅ `Crash_is_retried_and_then_goes_to_the_dlq` |
| Job that crashed the worker 3 times | DLQ without another run | ✅ `Job_that_killed_the_worker_three_times_goes_to_the_dlq_without_another_run` |
| Failed start page | a result, not a DLQ message | ✅ `Failed_start_page_is_a_result_and_not_a_dlq_message` |
| Poison message: not JSON, `{}`, `null`, empty, unknown schema version | DLQ + job of its key Failed | ✅ `Poison_message_goes_to_the_dlq_and_fails_the_job_of_its_key` (5 cases) |
| Poison message without a key | still goes to the DLQ | ✅ `Poison_message_without_a_key_still_goes_to_the_dlq` |
| Worker shutdown mid-job | job released, attempt not counted | ✅ `Shutdown_releases_the_job_without_using_an_attempt` |
| Kafka down | API health Degraded and still accepts jobs; worker Unhealthy | 🖐 |
| `docker compose down` / `up` | Kafka messages kept (volume) | 🖐 |

## 8. Database: keys, deletes, audit columns

| Edge case | Expected | Test |
|---|---|---|
| Only foreign keys to Jobs cascade; every key to Pages is NO ACTION | as designed | ✅ `ForeignKeyTests.Only_the_keys_to_Jobs_cascade_and_every_key_to_Pages_is_no_action` |
| Deleting a job with cycles in its graph | whole tree deleted in one statement | ✅ `Deleting_a_job_deletes_its_whole_tree_with_cycles_in_one_statement` · 🖐 SQL Server |
| Page discovered from a page that doesn't exist | rejected by the foreign key | ✅ `A_page_cannot_be_discovered_from_a_page_that_does_not_exist` |
| Deleting a parent page alone | rejected (NO ACTION) | ✅ `A_page_that_other_pages_were_discovered_from_cannot_be_deleted_alone` |
| Same URL in two jobs | two pages | ✅ `The_same_url_in_another_job_is_a_different_page` |
| Link to an already saved page / to itself | only an edge | ✅ `A_link_to_a_page_that_is_already_saved_only_adds_an_edge`, `A_page_that_links_to_itself...` |
| Page lookup | only the hashes of this page's links | ✅ `The_lookup_asks_only_for_the_hashes_of_the_links_of_this_page` |
| Insert / update | CreatedAt + UpdatedAt / only UpdatedAt | ✅ `PersistenceTests.Insert_sets_both_audit_columns`, `Update_changes_only_UpdatedAt` |
| Every table | has audit columns | ✅ `Every_table_has_audit_columns` |
| Column sizes | as documented | ✅ `ColumnLimitsTests.The_database_columns_have_the_documented_size` |
| Sequential GUIDs | grow in SQL Server sort order, unique across threads | ✅ `SequentialGuidTests` |
| Unique keys and cascades on real SQL Server | as designed | 🖐 (SQLite is used in automated tests) |

## 9. Observability and health

| Edge case | Expected | Test |
|---|---|---|
| `JobCreated` (API) | `jobId` is in the log scope | ✅ `ApiTests.The_job_id_is_in_the_log_scope_of_JobCreated` |
| `JobStarted` (worker) | `jobId` and `messageId` are in the log scope, and in every line the worker writes for the message | ✅ `CrawlJobHandlerTests.Every_log_line_of_a_job_has_the_job_id_and_the_message_id_in_its_scope` |
| `/health` in the API | 200 Healthy | ✅ `ApiTests.The_api_has_a_health_endpoint` · 🖐 Degraded with Kafka down |
| `/health` in the worker | 200 Healthy | ✅ `WorkerHostTests.The_worker_has_a_health_endpoint` · 🖐 503 with Kafka down |
| `/metrics` in the worker | 200 | ✅ `WorkerHostTests.The_worker_exposes_metrics` |

## 10. UI

| Edge case | Expected | Test |
|---|---|---|
| Start, progress, tree, history | full flow | 🖐 + `web/e2e/ui-check.mjs` (12 steps) |
| Invalid URL (`http://localhost`) | API 400 message shown, button works again | `web/e2e/ui-check.mjs` |
| Reload on `/jobs/:id`, unknown id, invalid id | page loads, error shown | `web/e2e/ui-check.mjs` |
