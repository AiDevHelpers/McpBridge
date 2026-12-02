import * as vscode from "vscode";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { startEvents } from "./events.js";
import { startIdeBridge } from "./ideBridge.js";
import { childProcessSpawner, findSolutionFile, startRoslynHelper, type RoslynWiring } from "./roslynHelper.js";

// The tray reads this record for the VS Code extension's version. It has the same JSON shape as the tray's ComponentVersionStore.
function defaultVersionFolder(): string {
    const programData = process.env.ProgramData ?? path.join(os.homedir(), "..", "..", "ProgramData");
    return path.join(programData, "AiDevHelpers", "versions");
}

// Written beside the target, then renamed over it, so a reader never sees half a record.
export function writeVersionRecord(folder: string, version: string, now: Date = new Date()): void {
    fs.mkdirSync(folder, { recursive: true });
    const target = path.join(folder, "vscode.json");
    const temp = `${target}.tmp`;
    fs.writeFileSync(temp, JSON.stringify({ Component: "VsCode", Version: version, ReportedUtc: now.toISOString() }));
    fs.renameSync(temp, target);
}

let roslyn: RoslynWiring | undefined;

// VS Code entry point. Starts the bridge and the events pipe for this window; both are disposed with the extension.
// The Roslyn helper starts for the workspace's solution file and stops on deactivate.
export function activate(context: vscode.ExtensionContext): void {
    try {
        writeVersionRecord(defaultVersionFolder(), String(context.extension.packageJSON.version ?? "0.0.0"));
    } catch {
        // The record is optional: without it the tray shows "not reported yet".
    }
    startIdeBridge(context);
    startEvents(context);
    roslyn = startRoslynHelper({
        extensionPath: context.extensionPath,
        workspaceFolder: vscode.workspace.workspaceFolders?.[0]?.uri.fsPath,
        spawner: childProcessSpawner,
        findSolution: findSolutionFile,
    });
}

export function deactivate(): void {
    // The bridge's disposables are registered on the context. The Roslyn helper is stopped here.
    roslyn?.stop();
    roslyn = undefined;
}
