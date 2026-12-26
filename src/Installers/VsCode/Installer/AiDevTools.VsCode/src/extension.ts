import * as vscode from "vscode";
import * as os from "node:os";
import * as path from "node:path";
import { startEvents } from "./events.js";
import { startIdeBridge } from "./ideBridge.js";
import { recordFor, writeVersionRecord } from "./versionRecord.js";
import { childProcessSpawner, createRoslynSupervisor, findSolutionFile, type RoslynSupervisor } from "./roslynHelper.js";

// The tray reads this record for the VS Code extension's version. It has the same JSON shape as the tray's ComponentVersionStore.
function defaultVersionFolder(): string {
    const programData = process.env.ProgramData ?? path.join(os.homedir(), "..", "..", "ProgramData");
    return path.join(programData, "AiDevHelpers", "versions");
}



let roslyn: RoslynSupervisor | undefined;

// VS Code entry point. Starts the bridge and the events pipe for this window; both are disposed with the extension.
// The Roslyn helper starts for the workspace's solution file, follows a change of workspace folder, and stops on deactivate.
export function activate(context: vscode.ExtensionContext): void {
    try {
        writeVersionRecord(defaultVersionFolder(), recordFor(vscode.env.appName), String(context.extension.packageJSON.version ?? "0.0.0"));
    } catch {
        // The record is optional: without it the tray shows "not reported yet".
    }
    startIdeBridge(context);
    startEvents(context);
    const supervisor = createRoslynSupervisor({
        extensionPath: context.extensionPath,
        spawner: childProcessSpawner,
        findSolution: findSolutionFile,
    });
    roslyn = supervisor;
    const openWorkspaceFolder = (): void => {
        supervisor.openFolder(vscode.workspace.workspaceFolders?.[0]?.uri.fsPath);
    };
    openWorkspaceFolder();
    context.subscriptions.push(vscode.workspace.onDidChangeWorkspaceFolders(openWorkspaceFolder));
}

export function deactivate(): void {
    // The bridge's disposables are registered on the context. The Roslyn helper is stopped here.
    roslyn?.close();
    roslyn = undefined;
}
