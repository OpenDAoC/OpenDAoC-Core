import test from "node:test";
import assert from "node:assert/strict";
import { acquireRequest, hasAllowedRole, isAdministrator, isAllowedDiscordLocation } from "../lib/access-control.js";

test("uses guild and channel allowlists as the request boundary", () => {
  const oldGuilds = process.env.DISCORD_ALLOWED_GUILD_IDS, oldChannels = process.env.DISCORD_ALLOWED_CHANNEL_IDS;
  process.env.DISCORD_ALLOWED_GUILD_IDS = "guild"; process.env.DISCORD_ALLOWED_CHANNEL_IDS = "channel";
  try {
    assert.equal(isAllowedDiscordLocation("guild", "channel"), true);
    assert.equal(isAllowedDiscordLocation("guild", "other"), false);
  } finally {
    if (oldGuilds === undefined) delete process.env.DISCORD_ALLOWED_GUILD_IDS; else process.env.DISCORD_ALLOWED_GUILD_IDS = oldGuilds;
    if (oldChannels === undefined) delete process.env.DISCORD_ALLOWED_CHANNEL_IDS; else process.env.DISCORD_ALLOWED_CHANNEL_IDS = oldChannels;
  }
});

test("enforces optional allowed and administrator roles", () => {
  const oldAllowed = process.env.DISCORD_ALLOWED_ROLE_IDS, oldAdmins = process.env.DISCORD_ADMIN_ROLE_IDS;
  process.env.DISCORD_ALLOWED_ROLE_IDS = "allowed"; process.env.DISCORD_ADMIN_ROLE_IDS = "admin";
  try {
    assert.equal(hasAllowedRole(["allowed"]), true); assert.equal(hasAllowedRole(["other"]), false);
    assert.equal(isAdministrator(["admin"]), true); assert.equal(isAdministrator(["allowed"]), false);
  } finally {
    if (oldAllowed === undefined) delete process.env.DISCORD_ALLOWED_ROLE_IDS; else process.env.DISCORD_ALLOWED_ROLE_IDS = oldAllowed;
    if (oldAdmins === undefined) delete process.env.DISCORD_ADMIN_ROLE_IDS; else process.env.DISCORD_ADMIN_ROLE_IDS = oldAdmins;
  }
});

test("enforces per-user concurrency", () => {
  const user = `test-${Date.now()}-${Math.random()}`;
  const first = acquireRequest(user), second = acquireRequest(user), third = acquireRequest(user);
  assert.equal(first.allowed, true); assert.equal(second.allowed, true); assert.equal(third.allowed, false);
  if (first.allowed) first.release(); if (second.allowed) second.release();
  const afterRelease = acquireRequest(user); assert.equal(afterRelease.allowed, true); if (afterRelease.allowed) afterRelease.release();
});
