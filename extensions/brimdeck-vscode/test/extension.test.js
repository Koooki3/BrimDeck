"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const net = require("node:net");
const crypto = require("node:crypto");
const {
  MAX_FRAME,
  computePipeName,
  encodeFrame,
  tryDecodeFrame,
  resolveEndpointAsync,
  sendFrame
} = require("../lib/pipe");
const {
  classifyHostApp,
  classifyEnvironment,
  sanitizePath
} = require("../lib/host");

test("computePipeName matches BrimDeck.Protocol.NoticeProtocol.PipeName", () => {
  const sid = "S-1-5-21-100-200-300-1001";
  const expectedHash = crypto.createHash("sha256").update(sid, "utf8").digest("hex").slice(0, 16);
  assert.equal(computePipeName(1, sid), `BrimDeck.Notices.1.${expectedHash}`);
});

test("encodeFrame and tryDecodeFrame round-trip and enforce 64 KiB frame limit", () => {
  const msg = { type: "status", eventId: "ev-1", appName: "VS Code" };
  const frame = encodeFrame(msg);
  assert.equal(frame.readInt32LE(0), frame.length - 4);
  const decoded = tryDecodeFrame(frame);
  assert.ok(decoded);
  assert.equal(decoded.message.version, 1);
  assert.equal(decoded.message.type, "status");
  assert.equal(decoded.message.eventId, "ev-1");
  assert.equal(decoded.rest.length, 0);

  assert.throws(() => encodeFrame({ type: "notify", body: "x".repeat(MAX_FRAME + 1) }), RangeError);
});

test("classifyHostApp and classifyEnvironment map IDEs and remote contexts", () => {
  assert.equal(classifyHostApp("Visual Studio Code"), "vscode");
  assert.equal(classifyHostApp("Visual Studio Code - Insiders"), "vscode-insiders");
  assert.equal(classifyHostApp("VSCodium"), "vscodium");
  assert.equal(classifyHostApp("Cursor"), "cursor");
  assert.equal(classifyHostApp("Windsurf"), "windsurf");
  assert.equal(classifyHostApp("Antigravity"), "antigravity");
  assert.equal(classifyHostApp("TRAE CN"), "trae-cn");
  assert.equal(classifyHostApp("Positron"), "positron");

  assert.deepEqual(classifyEnvironment(undefined, undefined), { env: "windows" });
  assert.deepEqual(classifyEnvironment("wsl", "wsl+Ubuntu-24.04"), { env: "wsl", distro: "Ubuntu-24.04" });
  assert.deepEqual(classifyEnvironment("ssh-remote", "ssh-remote+prod-box"), { env: "ssh", remoteHost: "prod-box" });
  assert.deepEqual(classifyEnvironment("dev-container", "dev-container+abc"), { env: "container", remoteHost: "dev-container+abc" });
  assert.equal(sanitizePath("C:\\Users\\alice\\repo"), "C:\\Users\\<user>\\repo");
  assert.equal(sanitizePath("C:\\Users\\Alice Smith\\repo"), "C:\\Users\\<user>\\repo");
  assert.equal(sanitizePath("/home/bob/work"), "/home/<user>/work");
  assert.equal(sanitizePath("/Users/Jane Doe/src"), "/Users/<user>/src");
});

test("resolveEndpointAsync resolves pipe override and local Windows endpoint asynchronously", async () => {
  assert.equal(await resolveEndpointAsync({ pipeOverride: "\\\\.\\pipe\\custom" }), "\\\\.\\pipe\\custom");
  if (process.platform === "win32") {
    const resolved = await resolveEndpointAsync();
    assert.ok(typeof resolved === "string" && resolved.startsWith("\\\\.\\pipe\\BrimDeck.Notices."));
  }
});

test("sendFrame exchanges frames over a real local Named Pipe server", async () => {
  const pipePath = process.platform === "win32"
    ? `\\\\.\\pipe\\BrimDeck.Test.VscodeBridge.${process.pid}.${Date.now()}`
    : `/tmp/brimdeck-vsc-test-${process.pid}-${Date.now()}.sock`;

  const received = [];
  const server = net.createServer((socket) => {
    let buf = Buffer.alloc(0);
    socket.on("data", (chunk) => {
      buf = Buffer.concat([buf, chunk]);
      const decoded = tryDecodeFrame(buf);
      if (!decoded) return;
      buf = decoded.rest;
      received.push(decoded.message);
      socket.write(encodeFrame({
        type: "reply",
        result: "accepted",
        detail: "bridge-ok",
        eventId: decoded.message.eventId
      }));
    });
  });

  await new Promise((resolve) => server.listen(pipePath, resolve));
  try {
    const reply = await sendFrame(pipePath, {
      type: "agent",
      eventId: "evt-real-1",
      appId: "vscode",
      appName: "Visual Studio Code",
      session: "ide-vscode-1",
      state: "started",
      sourceKind: "extension",
      readOnly: true
    }, 3000);
    assert.equal(reply.type, "reply");
    assert.equal(reply.result, "accepted");
    assert.equal(reply.detail, "bridge-ok");
    assert.equal(received.length, 1);
    assert.equal(received[0].sourceKind, "extension");
    assert.equal(received[0].readOnly, true);
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
});
