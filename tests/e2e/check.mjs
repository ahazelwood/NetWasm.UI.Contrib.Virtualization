// Pass/fail for the browser tests: each check prints ok or FAIL, and the process exits 1 if any failed.
let failed = 0;

export function check(name, ok, detail = "") {
  if (!ok) failed++;
  console.log(`${ok ? "ok  " : "FAIL"} ${name}${ok || !detail ? "" : "  " + detail}`);
}

// Exits explicitly, once stdout is flushed: a browser process that doesn't shut down cleanly would otherwise keep Node
// running after every check has passed.
export function finish() {
  console.log(failed ? `${failed} check(s) failed` : "all checks passed");
  const code = failed ? 1 : 0;
  process.stdout.write("", () => process.exit(code));
}
