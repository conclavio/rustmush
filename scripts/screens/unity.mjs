// The Unity client, for `run.mjs`. The editor plays it and takes its pictures, with `ScreenRun.cs` of its test assembly.
import { spawnSync } from "node:child_process";
import { closeSync, existsSync, openSync, readFileSync, rmSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const project = fileURLToPath(new URL("../../unity", import.meta.url));

/** Where the Unity Hub puts that version of the editor. UNITY_EDITOR names another place. */
export function editorPath(version, platform, env, home) {
  if (env.UNITY_EDITOR) return env.UNITY_EDITOR;
  if (platform === "win32") return `${env.ProgramFiles ?? "C:\\Program Files"}\\Unity\\Hub\\Editor\\${version}\\Editor\\Unity.exe`;
  if (platform === "darwin") return `/Applications/Unity/Hub/Editor/${version}/Unity.app/Contents/MacOS/Unity`;
  return `${home}/Unity/Hub/Editor/${version}/Editor/Unity`;
}

const version = () => /m_EditorVersion: (\S+)/.exec(readFileSync(join(project, "ProjectSettings/ProjectVersion.txt"), "utf8"))[1];
const editor = () => editorPath(version(), process.platform, process.env, homedir());

/** On Windows an open editor holds this file. */
function isOpen() {
  const lock = join(project, "Temp/UnityLockfile");
  if (!existsSync(lock)) return false;
  try {
    closeSync(openSync(lock, "r+"));
    return false;
  } catch {
    return true;
  }
}

export async function missing() {
  if (!existsSync(editor())) return `there is no Unity ${version()} at ${editor()} (UNITY_EDITOR can name another place)`;
  if (isOpen()) return "the project is open in Unity (close it, or take them there with TacSim -> Take Pictures)";
  return null;
}

export async function takeAll(ids, dir) {
  const index = join(dir, "index.json");
  const log = join(dir, "editor.log");
  // The editor writes it in the end, so an old one would hide that it did not get there.
  rmSync(index, { force: true });
  console.log(`unity: the editor opens and plays by itself. Leave its window alone. Its log is ${log}`);
  const env = { ...process.env, SCREENS_OUT: dir, SCREENS_IDS: [...ids].join() };
  const args = ["-projectPath", project, "-executeMethod", "TacSim.Tests.ScreenRun.TakeFromCli", "-logFile", log];
  spawnSync(editor(), args, { env, stdio: "ignore" });
  if (!existsSync(index)) return [...ids].map((id) => ({ id, size: "1920x1080", ok: false, why: `the editor did not get to the end, see ${log}` }));
  const { models, pictures } = JSON.parse(readFileSync(index, "utf8"));
  if (!models) console.log("unity: without the bought models, so gray boxes stand in for them");
  return pictures;
}
