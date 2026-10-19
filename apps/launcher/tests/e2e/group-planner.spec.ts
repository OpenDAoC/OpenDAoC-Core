import { expect, test, type Page, type TestInfo } from "@playwright/test";
import { mkdir } from "node:fs/promises";
import path from "node:path";
import { installLauncherMocks } from "./support";

const characters = [
  {
    id: "elin",
    name: "Elin",
    level: 35,
    realm: 1,
    classId: 6,
    className: "Cleric",
  },
  {
    id: "bran",
    name: "Bran",
    level: 50,
    realm: 1,
    classId: 2,
    className: "Armsman",
  },
];
const samplePlans = () => [
  {
    id: "barrows",
    objective: "Barrows after dark",
    leader: "Aldric",
    realm: 1,
    activity: "PvELeveling",
    minLevel: 30,
    maxLevel: 40,
    startTime: new Date(Date.now() + 86400000).toISOString(),
    isOwner: false,
    leaderOnline: false,
    roles: [{ id: "places", name: "Any", capacity: 5, accepted: 2 }],
    requests: [
      {
        id: "seren",
        characterName: "Seren",
        className: "Cleric",
        level: 35,
        role: "Any",
        accepted: true,
        isMine: false,
        online: false,
      },
      {
        id: "rowan",
        characterName: "Rowan",
        className: "Armsman",
        level: 37,
        role: "Any",
        accepted: true,
        isMine: false,
        online: true,
      },
    ],
  },
  {
    id: "frontier",
    objective: "Friday night frontier roam",
    leader: "Bran",
    realm: 1,
    activity: "RvR",
    minLevel: 45,
    maxLevel: 50,
    startTime: new Date(Date.now() + 2 * 86400000).toISOString(),
    isOwner: true,
    leaderOnline: true,
    roles: [{ id: "places", name: "Any", capacity: 5, accepted: 1 }],
    requests: [
      {
        id: "merrin",
        characterName: "Merrin",
        className: "Minstrel",
        level: 50,
        role: "Any",
        accepted: false,
        isMine: false,
        online: false,
      },
      {
        id: "aeron",
        characterName: "Aeron",
        className: "Cleric",
        level: 48,
        role: "Any",
        accepted: true,
        isMine: false,
        online: true,
      },
    ],
  },
  {
    id: "questing",
    objective: "A little help with epic quests",
    leader: "Isolde",
    realm: 1,
    activity: "Questing",
    minLevel: 30,
    maxLevel: 50,
    startTime: new Date(Date.now() + 3 * 86400000).toISOString(),
    isOwner: false,
    leaderOnline: false,
    roles: [{ id: "any", name: "Any", capacity: 4, accepted: 1 }],
    requests: [],
  },
];

async function mockPlanner(page: Page, endpoint: string, legacyRoles = false) {
  let postings = samplePlans();
  if (legacyRoles)
    postings[0].roles = [
      { id: "heals", name: "Heals", capacity: 2, accepted: 1 },
      { id: "tank", name: "Tank", capacity: 1, accepted: 0 },
    ];
  let availability = [
    {
      id: "candidate",
      realm: 1,
      activityCategory: "RvR",
      startTime: new Date(Date.now() + 2 * 86400000 - 3600000).toISOString(),
      endTime: new Date(Date.now() + 2 * 86400000 + 10800000).toISOString(),
      isMine: false,
      anyCharacter: false,
      characters: [
        {
          id: "caden",
          name: "Caden",
          level: 50,
          realm: 1,
          classId: 2,
          className: "Armsman",
        },
      ],
    },
    {
      id: "mine-available",
      realm: 1,
      activityCategory: "PvE",
      startTime: new Date(Date.now() + 86400000 - 3600000).toISOString(),
      endTime: new Date(Date.now() + 86400000 + 10800000).toISOString(),
      isMine: true,
      anyCharacter: false,
      characters: [characters[0]],
    },
  ];
  let invitations = [
    {
      id: "offer",
      availabilityId: "mine-available",
      postingId: "barrows",
      roleId: "places",
      role: "Any",
      isRecipient: true,
    },
  ];
  const commands: Record<string, any>[] = [];
  await page.route(endpoint, async (route) => {
    const command = route.request().postDataJSON();
    if (command.action === "list")
      return route.fulfill({
        json: {
          success: true,
          characters,
          postings,
          availability,
          invitations,
        },
      });
    commands.push(command);
    if (command.action === "set-availability")
      availability.push({
        id: "new-available",
        realm: command.realm || 1,
        activityCategory:
          command.activityType === 1
            ? "RvR"
            : command.activityType === 2
              ? "PvE"
              : "PvE / RvR",
        startTime: command.startTime,
        endTime:
          command.endTime ||
          new Date(
            new Date(command.startTime).getTime() + 6 * 3600000,
          ).toISOString(),
        isMine: true,
        anyCharacter: !command.characterId,
        characters: command.characterId
          ? characters.filter((c) => c.id === command.characterId)
          : characters,
      });
    if (command.action === "cancel-availability")
      availability = availability.filter(
        (a) => a.id !== command.availabilityId,
      );
    if (command.action === "offer")
      invitations.push({
        id: "sent",
        availabilityId: command.availabilityId,
        postingId: command.postingId,
        roleId: command.roleId,
        role: "Any",
        isRecipient: false,
      });
    if (command.action === "decline-offer")
      invitations = invitations.filter((i) => i.id !== command.invitationId);
    if (command.action === "accept-offer") {
      invitations = invitations.filter((i) => i.id !== command.invitationId);
      availability = availability.filter((a) => a.id !== "mine-available");
      postings[0].requests.push({
        id: "reserved",
        characterName: "Elin",
        className: "Cleric",
        level: 35,
        role: "Any",
        accepted: true,
        isMine: true,
        online: false,
      });
      postings[0].roles[0].accepted++;
    }
    if (command.action === "apply") {
      postings[0].requests.push({
        id: "mine",
        characterName: "Elin",
        className: "Cleric",
        level: 35,
        role: "Any",
        accepted: false,
        isMine: true,
        online: false,
      });
    }
    if (command.action === "accept") postings[1].requests[0].accepted = true;
    if (command.action === "withdraw")
      postings[0].requests = postings[0].requests.filter((r) => !r.isMine);
    if (command.action === "cancel")
      postings = postings.filter((p) => p.id !== command.postingId);
    return route.fulfill({
      json: {
        success: true,
        postingId: command.action === "accept-offer" ? "barrows" : undefined,
        message:
          command.action === "apply"
            ? "Application sent. The leader will review it."
            : "Plan updated.",
      },
    });
  });
  return commands;
}

async function screenshot(page: Page, info: TestInfo, name: string) {
  const directory = process.env.PLANNER_SCREENSHOTS;
  if (directory) await mkdir(directory, { recursive: true });
  const filename = directory
    ? path.join(directory, `${name}.png`)
    : info.outputPath(`${name}.png`);
  await page.screenshot({ path: filename, animations: "disabled" });
  await info.attach(name, { path: filename, contentType: "image/png" });
}

test("btgrp planner applies and withdraws using the shared API", async ({
  page,
}, info) => {
  page.on("pageerror", (error) =>
    console.log("Launcher page error:", error.message),
  );
  await installLauncherMocks(page);
  await page.route("http://localhost:5000/group/window**", (route) =>
    route.fulfill({
      json: {
        success: true,
        myCharacters: [],
        lfgCandidates: [],
        publicGroups: [],
        joinRequests: [],
        group: {
          memberCount: 0,
          members: [],
          isLeader: false,
          isPublic: false,
          isFull: false,
          bonusPercent: 0,
        },
      },
    }),
  );
  const commands = await mockPlanner(page, "**/lfg/planner");
  await page.goto("/btui/group?mock=1&btuiHost=cef");
  await page.getByRole("tab", { name: "Planner" }).click();
  await expect(page.getByTestId("group-barrows")).toBeVisible();
  await expect(page.getByText("Barrows after dark")).toBeHidden();
  await screenshot(page, info, "btgrp-planner");
  await page.getByTestId("group-barrows").click();
  await expect(page.getByLabel("Requested role", { exact: true })).toBeHidden();
  await page.getByRole("button", { name: "Apply to group" }).click();
  await expect(
    page.getByText("Application sent. Waiting for the leader's decision."),
  ).toBeVisible();
  await screenshot(page, info, "btgrp-application");
  expect(commands[0]).toMatchObject({
    action: "apply",
    postingId: "barrows",
    roleId: "places",
    characterId: "elin",
  });
  await page.getByRole("button", { name: "Withdraw", exact: true }).click();
  await expect(
    page.getByRole("button", { name: "Apply to group" }),
  ).toBeVisible();
  expect(commands[1]).toMatchObject({ action: "withdraw", requestId: "mine" });
});

test.describe("website planner", () => {
  test.skip(
    !process.env.PLANNER_WEBSITE_URL,
    "Set PLANNER_WEBSITE_URL to a running blackthorn-website dev server",
  );
  test.beforeEach(async ({ page }) => {
    await page.route("**/api/auth/verify", (route) =>
      route.fulfill({
        json: {
          user: {
            account: "planner-test",
            username: "planner-test",
            displayName: "Elin",
            discordLinked: true,
          },
        },
      }),
    );
    await page.route("**/api/account/home", (route) =>
      route.fulfill({ json: { success: true } }),
    );
  });

  test("browse, reserve and manage a group", async ({ page }, info) => {
    await page.setViewportSize({ width: 1440, height: 1000 });
    const commands = await mockPlanner(page, "**/api/groups/planner");
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups`);
    await expect(
      page.getByRole("heading", { name: "Group finder" }),
    ).toBeVisible();
    await screenshot(page, info, "website-groups");
    await page.getByTestId("group-frontier").click();
    await expect(
      page.getByRole("button", { name: "Accept", exact: true }),
    ).toBeVisible();
    await expect(
      page.getByText("L50 Minstrel", { exact: false }),
    ).toBeVisible();
    await expect(page.getByText("L48 Cleric", { exact: false })).toBeVisible();
    await screenshot(page, info, "website-manage-group");
    await page.getByRole("button", { name: "Accept", exact: true }).click();
    await expect(
      page.getByRole("button", { name: "Accept", exact: true }),
    ).toBeHidden();
    expect(commands[0]).toMatchObject({
      action: "accept",
      postingId: "frontier",
      requestId: "merrin",
    });
    await page
      .getByRole("button", { name: "Cancel plan", exact: true })
      .click();
    expect(commands).toHaveLength(1);
    await page.getByRole("button", { name: "Confirm cancellation" }).click();
    await expect(
      page.getByText(
        "This plan is no longer available in your characters' realms.",
      ),
    ).toBeVisible();
  });

  test("creates a plan with explicit UTC and open places", async ({
    page,
  }, info) => {
    const commands = await mockPlanner(page, "**/api/groups/planner");
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups`);
    await page.getByRole("button", { name: "+ Plan a group" }).click();
    await page.getByLabel("What's the plan?").fill("Saturday dungeon run");
    await page.getByLabel("Places to fill", { exact: true }).fill("3");
    await expect(page.getByRole("button", { name: "+ Add role" })).toBeHidden();
    await screenshot(page, info, "website-create-group");
    await page
      .getByRole("button", { name: "Create group plan", exact: true })
      .click();
    await expect(page.getByText("Plan updated.")).toBeVisible();
    expect(commands[0]).toMatchObject({
      action: "create",
      objective: "Saturday dungeon run",
      characterId: "elin",
      roles: [{ role: 0, countNeeded: 3 }],
    });
    expect(commands[0].startTime).toMatch(/Z$/);
  });

  test("existing role-based LFG posts retain their explicit requirements", async ({
    page,
  }) => {
    const commands = await mockPlanner(page, "**/api/groups/planner", true);
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups?plan=barrows`);
    await page
      .getByLabel("Requested role", { exact: true })
      .selectOption("tank");
    await page
      .getByRole("button", { name: "Apply to group", exact: true })
      .click();
    await expect(
      page.getByText("Application sent. Waiting for the leader's decision."),
    ).toBeVisible();
    expect(commands[0]).toMatchObject({ action: "apply", roleId: "tank" });
  });

  test("mobile links open the requested group without horizontal overflow", async ({
    page,
  }, info) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await mockPlanner(page, "**/api/groups/planner");
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups?plan=barrows`);
    await expect(
      page.getByRole("button", { name: "Apply to group" }),
    ).toBeVisible();
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(390);
    await screenshot(page, info, "website-mobile-group");
  });

  test("shows a real error rather than demo groups when the API fails", async ({
    page,
  }) => {
    await page.route("**/api/groups/planner", (route) =>
      route.fulfill({
        status: 502,
        json: { success: false, error: "The game service is unavailable." },
      }),
    );
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups`);
    await expect(
      page.getByLabel("Group planner").getByRole("alert"),
    ).toContainText("The game service is unavailable.");
    await expect(
      page.getByRole("heading", { name: "Barrows after dark" }),
    ).toBeHidden();
  });

  test("minimal group rows filter by activity, level and playtime", async ({
    page,
  }, info) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await mockPlanner(page, "**/api/groups/planner");
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups`);
    await expect(page.getByTestId("group-barrows")).toHaveText(/30–40PvE3/);
    await expect(page.getByText("Barrows after dark")).toBeHidden();
    await expect(page.getByText("Aldric")).toBeHidden();
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(390);
    await screenshot(page, info, "website-mobile-browse");
    await page.getByLabel("Filter by activity").selectOption("RvR");
    await expect(page.getByTestId("group-frontier")).toBeVisible();
    await expect(page.getByTestId("group-barrows")).toBeHidden();
    await page.getByLabel("Filter by level").fill("35");
    await expect(
      page.getByText("No groups match.", { exact: false }),
    ).toBeVisible();
    await page.getByRole("button", { name: "Clear filters" }).click();
    await page.getByText("Playtime · any time", { exact: true }).click();
    await page.getByLabel("Starts after (your time)").fill("2099-01-01T18:00");
    await expect(page.getByTestId("group-barrows")).toBeHidden();
    await page.getByRole("button", { name: "Clear filters" }).click();
    await page.getByTestId("group-barrows").click();
    await expect(
      page.getByRole("heading", { name: "Barrows after dark" }),
    ).toBeVisible();
  });

  test("players post realm availability and leaders send invitations without reserving a slot", async ({
    page,
  }, info) => {
    const commands = await mockPlanner(page, "**/api/groups/planner");
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups?view=players`);
    await page.getByRole("button", { name: "+ Post my availability" }).click();
    await page.getByLabel("Play as").selectOption("realm:1");
    await page.getByLabel("Preferred activity").selectOption("1");
    await screenshot(page, info, "website-post-availability");
    await page
      .getByRole("button", { name: "Post availability", exact: true })
      .click();
    await expect(page.getByTestId("availability-new-available")).toBeVisible();
    expect(commands[0]).toMatchObject({
      action: "set-availability",
      realm: 1,
      characterId: "",
      activityType: 1,
    });
    expect(commands[0].startTime).toMatch(/Z$/);
    expect(commands[0].endTime).toBeUndefined();
    const candidate = page.getByTestId("availability-candidate");
    await candidate.getByRole("button", { name: "Invite to a plan" }).click();
    await screenshot(page, info, "website-find-players");
    await expect(candidate.getByLabel("Offer role")).toBeHidden();
    await expect(candidate.getByText("Caden · L50 Armsman")).toBeVisible();
    await candidate.getByRole("button", { name: "Send invitation" }).click();
    await expect(
      candidate.getByRole("button", { name: "Invitation sent" }),
    ).toBeDisabled();
    expect(commands[1]).toMatchObject({
      action: "offer",
      availabilityId: "candidate",
      postingId: "frontier",
      roleId: "places",
    });
    await page
      .getByRole("button", { name: "Find a group", exact: true })
      .click();
    await expect(page.getByTestId("group-frontier")).toHaveAccessibleName(
      /4 spaces left/,
    );
  });

  test("recipient reviews an invitation before consenting to a reservation", async ({
    page,
  }, info) => {
    const commands = await mockPlanner(page, "**/api/groups/planner");
    await page.goto(`${process.env.PLANNER_WEBSITE_URL}/groups?view=mine`);
    await expect(
      page.getByRole("heading", { name: "Aldric invited you" }),
    ).toBeVisible();
    await expect(page.getByText(/No place reserved yet/)).toBeVisible();
    expect(commands).toHaveLength(0);
    await screenshot(page, info, "website-invitation");
    await page
      .getByRole("button", { name: "Accept invitation", exact: true })
      .click();
    expect(commands[0]).toMatchObject({
      action: "accept-offer",
      invitationId: "offer",
      characterId: "elin",
    });
    await expect(
      page.getByText("Your place is reserved. Be ready at the planned time."),
    ).toBeVisible();
    await page.getByRole("button", { name: "← All plans" }).click();
    await expect(
      page.getByRole("heading", { name: "Aldric invited you" }),
    ).toBeHidden();
  });
});
