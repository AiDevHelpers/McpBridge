import { describe, expect, test } from "vitest";
import { taskBeginPayload, taskDonePayload } from "./taskEvents.js";

describe("task event payloads", () => {
    test("taskBegin carries the task name", () => {
        expect(taskBeginPayload("build api")).toEqual({ name: "build api" });
    });

    test("taskDone reports ok when the exit code is 0", () => {
        expect(taskDonePayload("build api", 0)).toEqual({ name: "build api", ok: true });
    });

    test("taskDone reports not ok for a nonzero exit code", () => {
        expect(taskDonePayload("build api", 2)).toEqual({ name: "build api", ok: false });
    });

    test("taskDone reports ok as null when the exit code is unknown", () => {
        expect(taskDonePayload("watch", undefined)).toEqual({ name: "watch", ok: null });
    });
});
