// Payloads for the taskBegin and taskDone events. VS Code tasks are not always processes, so ok can be unknown (null).

/** The taskBegin payload: the task name. */
export function taskBeginPayload(name: string): { name: string } {
    return { name };
}

/** The taskDone payload. ok is true for exit code 0, false for any other code, and null when no exit code is known. */
export function taskDonePayload(name: string, exitCode: number | undefined): { name: string; ok: boolean | null } {
    return { name, ok: exitCode === undefined ? null : exitCode === 0 };
}
