import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { basename, dirname, isAbsolute, resolve } from "node:path";
import { pathToFileURL } from "node:url";

const SHA256 = /^[a-f0-9]{64}$/;
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;
const CASE_ID = /^[a-z0-9][a-z0-9._-]{2,95}$/;
const LEDGER_ID = /^[a-z0-9][a-z0-9._-]{7,127}$/;
const EVALUATION = new Set(["pass", "fail", "not_applicable", "not_evaluated"]);
const OUTCOMES = new Set(["success", "blocked", "failed", "cancelled", "expired"]);

function invariant(condition, message) {
  if (!condition) {
    throw new Error(message);
  }
}

function isObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function exactKeys(value, expected, context) {
  invariant(isObject(value), `${context} must be an object`);
  const actual = Object.keys(value).sort();
  const wanted = [...expected].sort();
  invariant(JSON.stringify(actual) === JSON.stringify(wanted),
    `${context} keys differ; expected=${wanted.join(",")} actual=${actual.join(",")}`);
}

function stringValue(value, context, { min = 0, max = Number.MAX_SAFE_INTEGER, pattern } = {}) {
  invariant(typeof value === "string", `${context} must be a string`);
  invariant(value.length >= min && value.length <= max, `${context} length is invalid`);
  if (pattern) {
    invariant(pattern.test(value), `${context} has invalid format`);
  }
}

function nullableString(value, context, options = {}) {
  if (value !== null) {
    stringValue(value, context, options);
  }
}

function integer(value, context, minimum, maximum = Number.MAX_SAFE_INTEGER) {
  invariant(Number.isInteger(value) && value >= minimum && value <= maximum, `${context} must be an integer in range`);
}

function numberValue(value, context, minimum = 0) {
  invariant(typeof value === "number" && Number.isFinite(value) && value >= minimum, `${context} must be a finite number`);
}

function nullableNumber(value, context, minimum = 0) {
  if (value !== null) {
    numberValue(value, context, minimum);
  }
}

function booleanValue(value, context) {
  invariant(typeof value === "boolean", `${context} must be a boolean`);
}

function sha256(value, context, nullable = false) {
  if (nullable && value === null) {
    return;
  }
  stringValue(value, context, { pattern: SHA256 });
}

function uuid(value, context) {
  stringValue(value, context, { pattern: UUID });
}

function timestamp(value, context) {
  stringValue(value, context, { min: 20, max: 40 });
  invariant(!Number.isNaN(Date.parse(value)) && /(?:Z|[+-]\d\d:\d\d)$/.test(value), `${context} must be an ISO date-time`);
}

function enumeration(value, values, context) {
  invariant(values.has(value), `${context} has unsupported value`);
}

function evaluation(value, context) {
  enumeration(value, EVALUATION, context);
}

function validateEnvironment(value, context) {
  exactKeys(value, ["environment_id", "windows_version", "architecture", "user_scope", "execution_scope"], context);
  stringValue(value.environment_id, `${context}.environment_id`, { min: 3, max: 128 });
  stringValue(value.windows_version, `${context}.windows_version`, { min: 3, max: 256 });
  invariant(value.architecture === "x64", `${context}.architecture must be x64`);
  enumeration(value.user_scope, new Set(["current_user", "clean_test_user"]), `${context}.user_scope`);
  enumeration(value.execution_scope, new Set(["isolated_workspace", "authorized_live_system"]), `${context}.execution_scope`);
}

function validateCandidate(value, context) {
  exactKeys(value, [
    "version", "identity", "git_commit", "git_tree", "source_sha256", "package_name", "package_sha256",
    "portable_sha256", "setup_sha256", "extension_sha256", "bridge_sha256", "handy_sha256",
    "config_schema_sha256", "protocol_schema_sha256", "run_schema_sha256"
  ], context);
  stringValue(value.version, `${context}.version`, { min: 1, max: 64 });
  enumeration(value.identity, new Set(["development_evidence", "release_candidate"]), `${context}.identity`);
  invariant(/^(?:[a-f0-9]{40}|[a-f0-9]{64})$/.test(value.git_commit), `${context}.git_commit is invalid`);
  invariant(/^(?:[a-f0-9]{40}|[a-f0-9]{64})$/.test(value.git_tree), `${context}.git_tree is invalid`);
  sha256(value.source_sha256, `${context}.source_sha256`);
  stringValue(value.package_name, `${context}.package_name`, { min: 1, max: 240, pattern: /^[^/\\]+$/ });
  sha256(value.package_sha256, `${context}.package_sha256`);
  sha256(value.portable_sha256, `${context}.portable_sha256`);
  sha256(value.setup_sha256, `${context}.setup_sha256`);
  sha256(value.extension_sha256, `${context}.extension_sha256`);
  sha256(value.bridge_sha256, `${context}.bridge_sha256`);
  sha256(value.handy_sha256, `${context}.handy_sha256`);
  sha256(value.config_schema_sha256, `${context}.config_schema_sha256`);
  sha256(value.protocol_schema_sha256, `${context}.protocol_schema_sha256`);
  sha256(value.run_schema_sha256, `${context}.run_schema_sha256`);
}

function validateRoute(value, context) {
  exactKeys(value, [
    "provider_id", "model_id", "route_id", "input_strategy", "consumer_origin",
    "fallback_enabled", "queue_position"
  ], context);
  enumeration(value.provider_id, new Set(["google_translate_web", "chromium_local"]), `${context}.provider_id`);
  enumeration(value.model_id, new Set([
    "google-translate-web-ru-en", "chromium-local-translator-ru-en", "translated-dictation-selected-ru-en"
  ]), `${context}.model_id`);
  stringValue(value.route_id, `${context}.route_id`, { min: 3, max: 128 });
  nullableString(value.input_strategy, `${context}.input_strategy`, { max: 64 });
  nullableString(value.consumer_origin, `${context}.consumer_origin`, { max: 256 });
  invariant(value.fallback_enabled === false, `${context}.fallback_enabled must be false`);
  integer(value.queue_position, `${context}.queue_position`, 0, 5);

  if (value.provider_id === "google_translate_web") {
    invariant(value.model_id === "google-translate-web-ru-en", `${context}.model_id does not match web provider`);
    invariant(value.route_id === "isolated_edge_playwright", `${context}.route_id is not the isolated Edge route`);
    invariant(value.input_strategy === "browser_input", `${context}.input_strategy is invalid for web provider`);
    invariant(value.consumer_origin === "https://translate.google.com", `${context}.consumer_origin is not the consumer page`);
  } else {
    invariant(value.model_id === "chromium-local-translator-ru-en", `${context}.model_id does not match local provider`);
    invariant(value.consumer_origin === null, `${context}.consumer_origin must be null for local provider`);
  }
}

function validateRequest(value, context) {
  exactKeys(value, [
    "request_id", "generation_id", "original_source_chars", "submitted_source_chars",
    "original_source_hash", "submitted_source_hash", "protected_span_count", "marker_required",
    "deadline_ms", "cancelled"
  ], context);
  uuid(value.request_id, `${context}.request_id`);
  uuid(value.generation_id, `${context}.generation_id`);
  integer(value.original_source_chars, `${context}.original_source_chars`, 1, 12000);
  if (value.submitted_source_chars !== null) {
    integer(value.submitted_source_chars, `${context}.submitted_source_chars`, 1, 12000);
  }
  sha256(value.original_source_hash, `${context}.original_source_hash`);
  sha256(value.submitted_source_hash, `${context}.submitted_source_hash`, true);
  integer(value.protected_span_count, `${context}.protected_span_count`, 0, 1024);
  booleanValue(value.marker_required, `${context}.marker_required`);
  integer(value.deadline_ms, `${context}.deadline_ms`, 1, 60000);
  booleanValue(value.cancelled, `${context}.cancelled`);
}

function validateBrowser(value, context, route) {
  exactKeys(value, [
    "playwright_version", "edge_version", "edge_channel", "headless", "context_policy",
    "main_profile_used", "window_activated", "visible_window_count_before",
    "visible_window_count_after", "visible_window_created", "manual_gate", "context_cleanup"
  ], context);
  nullableString(value.playwright_version, `${context}.playwright_version`, { max: 256 });
  nullableString(value.edge_version, `${context}.edge_version`, { max: 64 });
  nullableString(value.edge_channel, `${context}.edge_channel`, { max: 32 });
  invariant(value.headless === null || typeof value.headless === "boolean", `${context}.headless is invalid`);
  nullableString(value.context_policy, `${context}.context_policy`, { max: 64 });
  invariant(value.main_profile_used === false, `${context}.main_profile_used must be false`);
  booleanValue(value.window_activated, `${context}.window_activated`);
  integer(value.visible_window_count_before, `${context}.visible_window_count_before`, 0);
  integer(value.visible_window_count_after, `${context}.visible_window_count_after`, 0);
  booleanValue(value.visible_window_created, `${context}.visible_window_created`);
  nullableString(value.manual_gate, `${context}.manual_gate`, { max: 128 });
  evaluation(value.context_cleanup, `${context}.context_cleanup`);

  if (route.provider_id === "google_translate_web") {
    invariant(/^Microsoft\.Playwright\/[^;]+;pinned\/1\.61\.0;lock\/[a-f0-9]{64};driver\/[^;]+$/.test(value.playwright_version),
      `${context}.playwright_version is not the exact pinned runtime identity`);
    invariant(value.edge_channel === "msedge", `${context}.edge_channel must be msedge`);
    invariant(value.headless === true, `${context}.headless must be true`);
    invariant(value.context_policy === "non_persistent", `${context}.context_policy must be non_persistent`);
    invariant(value.window_activated === false, `${context}.window_activated must be false`);
    invariant(value.visible_window_created === false, `${context}.visible_window_created must be false`);
    invariant(value.visible_window_count_after <= value.visible_window_count_before,
      `${context} detected a new visible Edge window`);
  }
}

function validateHandy(value, context, environment) {
  exactKeys(value, [
    "evaluation_status", "version", "binary_sha256", "hotkey", "ordinary_mode_status",
    "target_application", "insertion_status", "insertion_count", "focus_status", "inserted_hash"
  ], context);
  evaluation(value.evaluation_status, `${context}.evaluation_status`);
  nullableString(value.version, `${context}.version`, { max: 64 });
  sha256(value.binary_sha256, `${context}.binary_sha256`, true);
  nullableString(value.hotkey, `${context}.hotkey`, { max: 64 });
  evaluation(value.ordinary_mode_status, `${context}.ordinary_mode_status`);
  nullableString(value.target_application, `${context}.target_application`, { max: 128 });
  evaluation(value.insertion_status, `${context}.insertion_status`);
  if (value.insertion_count !== null) {
    integer(value.insertion_count, `${context}.insertion_count`, 0, 1);
  }
  evaluation(value.focus_status, `${context}.focus_status`);
  sha256(value.inserted_hash, `${context}.inserted_hash`, true);

  if (environment.execution_scope === "isolated_workspace") {
    for (const name of ["evaluation_status", "ordinary_mode_status", "insertion_status", "focus_status"]) {
      invariant(value[name] === "not_evaluated", `${context}.${name} must be not_evaluated for isolated evidence`);
    }
    for (const name of ["version", "binary_sha256", "hotkey", "target_application", "insertion_count", "inserted_hash"]) {
      invariant(value[name] === null, `${context}.${name} must be null for isolated evidence`);
    }
  }
}

function validateEvidence(value, context) {
  exactKeys(value, [
    "source_readback_hash", "production_result_hash", "witness_result_hash", "bridge_response_hash",
    "marker_present", "locator_strategy_id", "witness_strategy_id", "protected_spans_restored",
    "normalization_id", "target_mutation_observed", "screenshot_sha256", "locator"
  ], context);
  sha256(value.source_readback_hash, `${context}.source_readback_hash`, true);
  sha256(value.production_result_hash, `${context}.production_result_hash`, true);
  sha256(value.witness_result_hash, `${context}.witness_result_hash`, true);
  sha256(value.bridge_response_hash, `${context}.bridge_response_hash`, true);
  invariant(value.marker_present === null || typeof value.marker_present === "boolean", `${context}.marker_present is invalid`);
  nullableString(value.locator_strategy_id, `${context}.locator_strategy_id`, { max: 512 });
  nullableString(value.witness_strategy_id, `${context}.witness_strategy_id`, { max: 512 });
  evaluation(value.protected_spans_restored, `${context}.protected_spans_restored`);
  invariant(value.normalization_id === "google-text-normalization-v1", `${context}.normalization_id is unsupported`);
  invariant(value.target_mutation_observed === null || typeof value.target_mutation_observed === "boolean",
    `${context}.target_mutation_observed is invalid`);
  sha256(value.screenshot_sha256, `${context}.screenshot_sha256`, true);
  stringValue(value.locator, `${context}.locator`, { min: 1, max: 512, pattern: /^[^\r\n]+$/ });
}

function validateMetrics(value, context) {
  exactKeys(value, ["queue_ms", "browser_start_ms", "page_ms", "translation_ms", "total_ms"], context);
  numberValue(value.queue_ms, `${context}.queue_ms`);
  nullableNumber(value.browser_start_ms, `${context}.browser_start_ms`);
  nullableNumber(value.page_ms, `${context}.page_ms`);
  nullableNumber(value.translation_ms, `${context}.translation_ms`);
  numberValue(value.total_ms, `${context}.total_ms`);
  invariant(value.total_ms + 1 >= value.queue_ms, `${context}.total_ms is less than queue_ms`);
  if (value.translation_ms !== null) {
    invariant(value.total_ms + 5 >= value.translation_ms, `${context}.total_ms is less than translation_ms`);
  }
}

function validateOutcome(value, context) {
  exactKeys(value, ["status", "error_code", "critical_failure", "terminal_count"], context);
  enumeration(value.status, OUTCOMES, `${context}.status`);
  nullableString(value.error_code, `${context}.error_code`, { min: 1, max: 128, pattern: /^[A-Z][A-Z0-9_]*$/ });
  booleanValue(value.critical_failure, `${context}.critical_failure`);
  invariant(value.terminal_count === 1, `${context}.terminal_count must be exactly 1`);
  if (value.status === "success") {
    invariant(value.error_code === null, `${context}.error_code must be null for success`);
    invariant(value.critical_failure === false, `${context}.critical_failure must be false for success`);
  } else {
    invariant(value.error_code !== null, `${context}.error_code is required for non-success`);
  }
}

function validatePrivacy(value, context) {
  exactKeys(value, [
    "content_logged", "secrets_present", "main_profile_access", "source_url_logged",
    "redaction_passed", "network_audit_status"
  ], context);
  invariant(value.content_logged === false, `${context}.content_logged must be false`);
  invariant(value.secrets_present === false, `${context}.secrets_present must be false`);
  invariant(value.main_profile_access === false, `${context}.main_profile_access must be false`);
  invariant(value.source_url_logged === false, `${context}.source_url_logged must be false`);
  invariant(value.redaction_passed === true, `${context}.redaction_passed must be true`);
  evaluation(value.network_audit_status, `${context}.network_audit_status`);
}

export function validateRunRecord(record, context = "run") {
  exactKeys(record, [
    "schema_version", "run_id", "case_id", "repetition", "started_at", "completed_at",
    "environment", "candidate", "route", "request", "browser", "handy", "evidence",
    "metrics", "outcome", "privacy"
  ], context);
  invariant(record.schema_version === "1.1", `${context}.schema_version must be 1.1`);
  uuid(record.run_id, `${context}.run_id`);
  stringValue(record.case_id, `${context}.case_id`, { pattern: CASE_ID });
  integer(record.repetition, `${context}.repetition`, 1);
  timestamp(record.started_at, `${context}.started_at`);
  timestamp(record.completed_at, `${context}.completed_at`);
  invariant(Date.parse(record.completed_at) >= Date.parse(record.started_at), `${context} completed before it started`);
  validateEnvironment(record.environment, `${context}.environment`);
  validateCandidate(record.candidate, `${context}.candidate`);
  validateRoute(record.route, `${context}.route`);
  validateRequest(record.request, `${context}.request`);
  validateBrowser(record.browser, `${context}.browser`, record.route);
  validateHandy(record.handy, `${context}.handy`, record.environment);
  validateEvidence(record.evidence, `${context}.evidence`);
  validateMetrics(record.metrics, `${context}.metrics`);
  validateOutcome(record.outcome, `${context}.outcome`);
  validatePrivacy(record.privacy, `${context}.privacy`);

  invariant(record.run_id === record.request.request_id, `${context} run_id/request_id mismatch`);
  if (record.outcome.status === "success") {
    invariant(record.request.cancelled === false, `${context} successful request cannot be cancelled`);
    invariant(record.request.submitted_source_hash !== null, `${context} successful request lacks submitted hash`);
    invariant(record.request.submitted_source_chars !== null, `${context} successful request lacks submitted length`);
    invariant(record.evidence.source_readback_hash === record.request.submitted_source_hash,
      `${context} source readback does not match submitted source`);
    invariant(record.evidence.production_result_hash !== null, `${context} successful request lacks production hash`);
    invariant(record.evidence.production_result_hash === record.evidence.witness_result_hash,
      `${context} production and second DOM witness hashes differ`);
    invariant(record.evidence.bridge_response_hash !== null, `${context} successful request lacks bridge hash`);
    invariant(record.evidence.target_mutation_observed === true,
      `${context} successful request lacks post-submit target mutation proof`);
    invariant(record.browser.context_cleanup === "pass", `${context} successful request lacks context cleanup proof`);
    invariant(record.browser.manual_gate === "clear", `${context} successful request manual gate is not clear`);
    if (record.request.marker_required) {
      invariant(record.evidence.marker_present === true, `${context} required marker is absent`);
    }
    if (record.request.protected_span_count === 0) {
      invariant(record.evidence.protected_spans_restored === "not_applicable",
        `${context} protected-span status must be not_applicable`);
      invariant(record.evidence.bridge_response_hash === record.evidence.production_result_hash,
        `${context} unprotected bridge and production hashes differ`);
    } else {
      invariant(record.evidence.protected_spans_restored === "pass", `${context} protected spans were not restored`);
    }
  }
  return record;
}

export function validateRunRecords(records, expectations = {}) {
  invariant(Array.isArray(records) && records.length > 0, "run record set must not be empty");
  const runIds = new Set();
  const generationIds = new Set();
  const caseRepetitions = new Set();
  let candidateIdentity;
  for (let index = 0; index < records.length; index += 1) {
    const record = validateRunRecord(records[index], `runs[${index}]`);
    invariant(!runIds.has(record.run_id), `duplicate run_id at runs[${index}]`);
    invariant(!generationIds.has(record.request.generation_id), `duplicate generation_id at runs[${index}]`);
    const caseRepetition = `${record.case_id}\u0000${record.repetition}`;
    invariant(!caseRepetitions.has(caseRepetition), `duplicate case/repetition at runs[${index}]`);
    runIds.add(record.run_id);
    generationIds.add(record.request.generation_id);
    caseRepetitions.add(caseRepetition);
    const candidate = JSON.stringify(record.candidate);
    candidateIdentity ??= candidate;
    invariant(candidate === candidateIdentity, `candidate identity changed at runs[${index}]`);
  }

  if (expectations.count !== undefined) {
    invariant(records.length === expectations.count, `expected ${expectations.count} records, got ${records.length}`);
  }
  if (expectations.allSuccess) {
    invariant(records.every(record => record.outcome.status === "success"), "not every run completed successfully");
  }
  if (expectations.candidateSource) {
    invariant(records.every(record => record.candidate.source_sha256 === expectations.candidateSource),
      "candidate source hash does not match expectation");
  }
  if (expectations.candidatePackage) {
    invariant(records.every(record => record.candidate.package_sha256 === expectations.candidatePackage),
      "candidate package hash does not match expectation");
  }
  if (expectations.cases) {
    for (const [caseId, count] of expectations.cases) {
      invariant(records.filter(record => record.case_id === caseId).length === count,
        `expected ${count} runs for ${caseId}`);
    }
  }
  return records;
}

export function validateLedgerEntry(entry, context = "ledger") {
  exactKeys(entry, [
    "schema_version", "ledger_id", "recorded_at", "candidate_version", "subject",
    "artifact_sha256", "evidence_class", "promotion_eligible", "status", "decision",
    "run_count", "limitations", "evidence_locator"
  ], context);
  invariant(entry.schema_version === "1.0", `${context}.schema_version must be 1.0`);
  stringValue(entry.ledger_id, `${context}.ledger_id`, { pattern: LEDGER_ID });
  timestamp(entry.recorded_at, `${context}.recorded_at`);
  stringValue(entry.candidate_version, `${context}.candidate_version`, { min: 1, max: 64 });
  stringValue(entry.subject, `${context}.subject`, { min: 3, max: 256 });
  sha256(entry.artifact_sha256, `${context}.artifact_sha256`, true);
  enumeration(entry.evidence_class, new Set([
    "artifact_integrity", "static_analysis", "isolated_live_runtime", "authorized_live_system",
    "offline_replay", "mixed", "reported_only", "design_decision"
  ]), `${context}.evidence_class`);
  booleanValue(entry.promotion_eligible, `${context}.promotion_eligible`);
  enumeration(entry.status, new Set(["pass", "failed", "blocked", "not_evaluated", "completed", "hold"]), `${context}.status`);
  stringValue(entry.decision, `${context}.decision`, { pattern: /^[a-z0-9][a-z0-9._-]{2,127}$/ });
  integer(entry.run_count, `${context}.run_count`, 0);
  invariant(Array.isArray(entry.limitations) && entry.limitations.length <= 64, `${context}.limitations must be an array`);
  const limitations = new Set();
  for (let index = 0; index < entry.limitations.length; index += 1) {
    stringValue(entry.limitations[index], `${context}.limitations[${index}]`, { min: 1, max: 512 });
    invariant(!limitations.has(entry.limitations[index]), `${context}.limitations contains duplicates`);
    limitations.add(entry.limitations[index]);
  }
  stringValue(entry.evidence_locator, `${context}.evidence_locator`, { min: 1, max: 512, pattern: /^[^\r\n]+$/ });
  if (entry.status === "pass") {
    invariant(entry.artifact_sha256 !== null && entry.run_count > 0, `${context} pass lacks hashed run evidence`);
  }
  if (entry.candidate_version.includes("alpha")) {
    invariant(entry.promotion_eligible === false, `${context} alpha evidence cannot be promotion eligible`);
  }
  return entry;
}

export function validateLedgerEntries(entries, { records, artifactRoot } = {}) {
  invariant(Array.isArray(entries) && entries.length > 0, "ledger must not be empty");
  const ids = new Set();
  for (let index = 0; index < entries.length; index += 1) {
    const entry = validateLedgerEntry(entries[index], `ledger[${index}]`);
    invariant(!ids.has(entry.ledger_id), `duplicate ledger_id at ledger[${index}]`);
    ids.add(entry.ledger_id);
    if (records) {
      invariant(entry.run_count === records.length, `ledger[${index}] run_count mismatch`);
      invariant(records.every(record => record.candidate.version === entry.candidate_version),
        `ledger[${index}] candidate version mismatch`);
      if (entry.status === "pass") {
        invariant(records.every(record => record.outcome.status === "success"),
          `ledger[${index}] claims pass for a non-success run set`);
      }
    }
    if (artifactRoot) {
      invariant(!isAbsolute(entry.evidence_locator), `ledger[${index}] evidence locator must be relative`);
      const root = resolve(artifactRoot);
      const artifact = resolve(root, entry.evidence_locator);
      invariant(artifact === root || artifact.startsWith(`${root}\\`) || artifact.startsWith(`${root}/`),
        `ledger[${index}] evidence locator escapes its root`);
      const bytes = readFileSync(artifact);
      const actualHash = createHash("sha256").update(bytes).digest("hex");
      invariant(actualHash === entry.artifact_sha256, `ledger[${index}] artifact hash mismatch`);
    }
  }
  return entries;
}

export function parseJsonLines(text, label) {
  invariant(typeof text === "string" && text.length > 0, `${label} is empty`);
  invariant(text.charCodeAt(0) !== 0xfeff, `${label} must be UTF-8 without BOM`);
  const lines = text.split(/\r?\n/);
  if (lines.at(-1) === "") {
    lines.pop();
  }
  invariant(lines.length > 0 && lines.every(line => line.length > 0), `${label} contains a blank line`);
  return lines.map((line, index) => {
    try {
      return JSON.parse(line);
    } catch {
      throw new Error(`${label}:${index + 1} is not valid JSON`);
    }
  });
}

function readJsonLines(path) {
  return parseJsonLines(readFileSync(path, "utf8"), path);
}

function hashFile(path) {
  return createHash("sha256").update(readFileSync(path)).digest("hex");
}

function validateCandidateFiles(records, args) {
  const candidate = records[0].candidate;
  if (args["candidate-source-artifact"]) {
    const sourcePath = resolve(args["candidate-source-artifact"]);
    invariant(hashFile(sourcePath) === candidate.source_sha256, "candidate source artifact hash mismatch");
  }
  if (args["candidate-package-artifact"]) {
    const packagePath = resolve(args["candidate-package-artifact"]);
    invariant(hashFile(packagePath) === candidate.package_sha256, "candidate package artifact hash mismatch");
    invariant(basename(packagePath) === candidate.package_name, "candidate package artifact name mismatch");
  }
  if (args["schema-root"]) {
    const schemaRoot = resolve(args["schema-root"]);
    for (const [name, expected] of [
      ["config.schema.v4.json", candidate.config_schema_sha256],
      ["native-protocol.schema.v2.json", candidate.protocol_schema_sha256],
      ["run-record.schema.json", candidate.run_schema_sha256]
    ]) {
      invariant(hashFile(resolve(schemaRoot, name)) === expected, `candidate schema hash mismatch: ${name}`);
    }
  }
}

function parseArguments(values) {
  const parsed = { cases: [] };
  for (let index = 0; index < values.length; index += 1) {
    const name = values[index];
    if (name === "--self-test" || name === "--expect-all-success") {
      parsed[name.slice(2)] = true;
      continue;
    }
    invariant(name.startsWith("--") && index + 1 < values.length, `invalid option ${name}`);
    const value = values[++index];
    if (name === "--expect-case") {
      const match = /^(?<id>[a-z0-9][a-z0-9._-]{2,95})=(?<count>[1-9][0-9]*)$/.exec(value);
      invariant(match, `invalid --expect-case value ${value}`);
      parsed.cases.push([match.groups.id, Number.parseInt(match.groups.count, 10)]);
    } else {
      invariant(parsed[name.slice(2)] === undefined, `duplicate option ${name}`);
      parsed[name.slice(2)] = value;
    }
  }
  return parsed;
}

function makeSelfTestRecord() {
  const hashA = "a".repeat(64);
  const hashB = "b".repeat(64);
  return {
    schema_version: "1.1",
    run_id: "123e4567-e89b-42d3-a456-426614174000",
    case_id: "self.valid",
    repetition: 1,
    started_at: "2026-08-08T00:00:00.0000000+00:00",
    completed_at: "2026-08-08T00:00:01.0000000+00:00",
    environment: {
      environment_id: "self-test", windows_version: "Windows self-test", architecture: "x64",
      user_scope: "current_user", execution_scope: "isolated_workspace"
    },
    candidate: {
      version: "0.4.0-alpha.1", identity: "development_evidence",
      git_commit: "1".repeat(40), git_tree: "2".repeat(40), source_sha256: hashA,
      package_name: "Portable.zip", package_sha256: hashB, portable_sha256: hashB,
      setup_sha256: hashA, extension_sha256: hashB, bridge_sha256: hashA, handy_sha256: hashB,
      config_schema_sha256: hashA,
      protocol_schema_sha256: hashB, run_schema_sha256: hashA
    },
    route: {
      provider_id: "google_translate_web", model_id: "google-translate-web-ru-en",
      route_id: "isolated_edge_playwright", input_strategy: "browser_input",
      consumer_origin: "https://translate.google.com", fallback_enabled: false, queue_position: 0
    },
    request: {
      request_id: "123e4567-e89b-42d3-a456-426614174000",
      generation_id: "223e4567-e89b-42d3-a456-426614174000", original_source_chars: 10,
      submitted_source_chars: 10, original_source_hash: hashA, submitted_source_hash: hashA,
      protected_span_count: 0, marker_required: false, deadline_ms: 30000, cancelled: false
    },
    browser: {
      playwright_version: `Microsoft.Playwright/1.0.0+self-test;pinned/1.61.0;lock/${"4".repeat(64)};driver/self-test`,
      edge_version: "151.0.4129.59", edge_channel: "msedge",
      headless: true, context_policy: "non_persistent", main_profile_used: false,
      window_activated: false, visible_window_count_before: 0, visible_window_count_after: 0,
      visible_window_created: false, manual_gate: "clear", context_cleanup: "pass"
    },
    handy: {
      evaluation_status: "not_evaluated", version: null, binary_sha256: null, hotkey: null,
      ordinary_mode_status: "not_evaluated", target_application: null,
      insertion_status: "not_evaluated", insertion_count: null,
      focus_status: "not_evaluated", inserted_hash: null
    },
    evidence: {
      source_readback_hash: hashA, production_result_hash: hashB, witness_result_hash: hashB,
      bridge_response_hash: hashB, marker_present: null, locator_strategy_id: "locator.v1",
      witness_strategy_id: "witness.v1", protected_spans_restored: "not_applicable",
      normalization_id: "google-text-normalization-v1", target_mutation_observed: true,
      screenshot_sha256: null,
      locator: "self.jsonl#line=1"
    },
    metrics: { queue_ms: 0, browser_start_ms: null, page_ms: null, translation_ms: 900, total_ms: 1000 },
    outcome: { status: "success", error_code: null, critical_failure: false, terminal_count: 1 },
    privacy: {
      content_logged: false, secrets_present: false, main_profile_access: false,
      source_url_logged: false, redaction_passed: true, network_audit_status: "not_evaluated"
    }
  };
}

function runSelfTest() {
  const valid = makeSelfTestRecord();
  validateRunRecords([valid], { count: 1, allSuccess: true });
  const duplicate = structuredClone(valid);
  let rejected = 0;
  for (const mutate of [
    record => { record.outcome.terminal_count = 2; },
    record => { record.evidence.witness_result_hash = "c".repeat(64); },
    record => { record.browser.main_profile_used = true; },
    record => { record.unexpected = true; }
  ]) {
    const invalid = structuredClone(duplicate);
    mutate(invalid);
    try {
      validateRunRecords([invalid]);
    } catch {
      rejected += 1;
    }
  }
  invariant(rejected === 4, `self-test rejected ${rejected}/4 invalid records`);
  validateLedgerEntries([{
    schema_version: "1.0", ledger_id: "hdt.self.test.20260808", recorded_at: "2026-08-08T00:00:02Z",
    candidate_version: "0.4.0-alpha.1", subject: "self-test evidence", artifact_sha256: "d".repeat(64),
    evidence_class: "isolated_live_runtime", promotion_eligible: false, status: "pass",
    decision: "isolated_gate_pass", run_count: 1,
    limitations: ["Real-system gates remain not_evaluated"], evidence_locator: "self.jsonl"
  }], { records: [valid] });
  const expectedFailure = structuredClone(valid);
  expectedFailure.run_id = "323e4567-e89b-42d3-a456-426614174000";
  expectedFailure.candidate.version = "0.4.0-rc.5";
  expectedFailure.candidate.identity = "release_candidate";
  expectedFailure.request.request_id = expectedFailure.run_id;
  expectedFailure.request.cancelled = true;
  expectedFailure.evidence.source_readback_hash = null;
  expectedFailure.evidence.production_result_hash = null;
  expectedFailure.evidence.witness_result_hash = null;
  expectedFailure.evidence.bridge_response_hash = null;
  expectedFailure.evidence.target_mutation_observed = null;
  expectedFailure.outcome.status = "cancelled";
  expectedFailure.outcome.error_code = "TRANSLATION_CANCELLED";
  validateRunRecords([expectedFailure], { count: 1 });
  validateLedgerEntries([{
    schema_version: "1.0", ledger_id: "hdt.self.expected-failure.20260810", recorded_at: "2026-08-10T00:00:02Z",
    candidate_version: "0.4.0-rc.5", subject: "self-test expected failure", artifact_sha256: "e".repeat(64),
    evidence_class: "isolated_live_runtime", promotion_eligible: true, status: "completed",
    decision: "isolated_edge_expected_failure_suite_completed", run_count: 1,
    limitations: ["Expected cancellation is a successful negative case"], evidence_locator: "self-failure.jsonl"
  }], { records: [expectedFailure] });
  return { valid_records: 2, rejected_invalid_records: rejected, valid_ledger_entries: 2 };
}

function main() {
  const args = parseArguments(process.argv.slice(2));
  if (args["self-test"]) {
    console.log(JSON.stringify({ status: "PASS", mode: "self-test", ...runSelfTest() }));
    return;
  }
  invariant(args.runs, "--runs is required");
  const runPath = resolve(args.runs);
  const records = readJsonLines(runPath);
  const count = args["expect-count"] === undefined ? undefined : Number.parseInt(args["expect-count"], 10);
  if (count !== undefined) {
    invariant(Number.isInteger(count) && count > 0, "--expect-count must be a positive integer");
  }
  for (const name of ["expect-candidate-source", "expect-candidate-package"]) {
    if (args[name] !== undefined) {
      sha256(args[name], `--${name}`);
    }
  }
  validateRunRecords(records, {
    count,
    allSuccess: args["expect-all-success"] === true,
    candidateSource: args["expect-candidate-source"],
    candidatePackage: args["expect-candidate-package"],
    cases: args.cases
  });
  validateCandidateFiles(records, args);

  let ledgerCount = 0;
  if (args.ledger) {
    const ledgerPath = resolve(args.ledger);
    const ledger = readJsonLines(ledgerPath);
    validateLedgerEntries(ledger, { records, artifactRoot: dirname(ledgerPath) });
    ledgerCount = ledger.length;
  }
  console.log(JSON.stringify({
    status: "PASS",
    run_records: records.length,
    success_records: records.filter(record => record.outcome.status === "success").length,
    ledger_entries: ledgerCount,
    candidate_version: records[0].candidate.version,
    candidate_source_sha256: records[0].candidate.source_sha256,
    candidate_package_sha256: records[0].candidate.package_sha256
  }));
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  try {
    main();
  } catch (error) {
    console.error(`FAIL evidence validation: ${error instanceof Error ? error.message : String(error)}`);
    process.exitCode = 1;
  }
}
