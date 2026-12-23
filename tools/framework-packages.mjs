// Packs NetWasm.UI from a local checkout into artifacts/framework, for building against framework changes that aren't
// released yet. The version is NwUiVersion in Directory.Build.props; it names the commits, so a package in the NuGet
// cache is never mistaken for another build.
//   node tools/framework-packages.mjs <NetWasm.UI checkout>
import { readFileSync, mkdirSync } from "node:fs";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import { join } from "node:path";

const checkout = process.argv[2];
if (!checkout) {
  console.error("usage: node tools/framework-packages.mjs <NetWasm.UI checkout>");
  process.exit(2);
}
const root = fileURLToPath(new URL("..", import.meta.url));
const version = /<NwUiVersion>([^<]+)</.exec(readFileSync(join(root, "Directory.Build.props"), "utf8"))[1];
const feed = join(root, "artifacts", "framework");
mkdirSync(feed, { recursive: true });
for (const project of ["NetWasm.UI", "NetWasm.UI.Browser", "NetWasm.UI.Testing", "NetWasm.UI.Server"]) {
  const run = spawnSync("dotnet", ["pack", join("src", project), "-c", "Release", `-p:Version=${version}`, "-o", feed,
    "--nologo", "-v:q", "-m:4", "-nodeReuse:false", "-p:UseSharedCompilation=false"], { cwd: checkout, stdio: "inherit" });
  if (run.status !== 0) process.exit(run.status ?? 1);
}
console.log(`NetWasm.UI ${version} is in ${feed}`);
