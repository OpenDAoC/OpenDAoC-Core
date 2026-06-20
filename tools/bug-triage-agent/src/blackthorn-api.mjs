export async function createBugTicket(config, draft) {
  const response = await fetch(`${config.apiBaseUrl}/bugs/report`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      BTAPI_KEY: config.btApiKey,
    },
    body: JSON.stringify(draft),
  });

  const body = await response.json().catch(() => null);
  if (!response.ok || body?.success === false) {
    throw new Error(`Failed to create bug ticket (${response.status}): ${JSON.stringify(body)}`);
  }

  return body.bug;
}
