import * as fs from "node:fs";
import * as path from "node:path";

// The version record the tray reads (same JSON shape as the tray's ComponentVersionStore). Insiders writes its own record, so
// its install and stable's do not overwrite each other.
export interface VersionRecordTarget {
    component: string;
    file: string;
}

export function recordFor(appName: string): VersionRecordTarget {
    return /insiders/i.test(appName)
        ? { component: "VsCodeInsiders", file: "vscode-insiders.json" }
        : { component: "VsCode", file: "vscode.json" };
}

// Written beside the target, then renamed over it, so a reader never sees half a record.
export function writeVersionRecord(folder: string, target: VersionRecordTarget, version: string, now: Date = new Date()): void {
    fs.mkdirSync(folder, { recursive: true });
    const file = path.join(folder, target.file);
    const temp = `${file}.tmp`;
    fs.writeFileSync(temp, JSON.stringify({ Component: target.component, Version: version, ReportedUtc: now.toISOString() }));
    fs.renameSync(temp, file);
}
