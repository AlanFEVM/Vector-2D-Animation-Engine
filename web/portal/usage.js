const query = `query Usage($account: string!, $start: Time!, $end: Time!) {
  viewer {
    accounts(filter: {accountTag: $account}) {
      workers: workersInvocationsAdaptive(limit: 1, filter: {
        datetime_geq: $start, datetime_leq: $end
      }) { sum { requests } }
      d1: d1AnalyticsAdaptiveGroups(limit: 1, filter: {
        datetimeHour_geq: $start, datetimeHour_leq: $end
      }) { sum { rowsRead rowsWritten } }
    }
  }
}`;

// Direct Upload deployments are a project budget, not the account's build meter.
async function monthlyDeployments(account, token, end) {
  const month = end.slice(0, 7);
  const signal = AbortSignal.timeout(10000);
  const ids = new Set();
  const url = "https://api.cloudflare.com/client/v4/accounts/" +
    account + "/pages/projects/vector2d-animation/deployments";
  let previous = Infinity;
  for (let page = 1; page <= 30; page++) {
    const response = await fetch(url + "?per_page=100&page=" + page, {
      headers: { Authorization: "Bearer " + token }, signal, redirect: "error",
    });
    if (!response.ok) return null;
    const { success, result, result_info: info } = await response.json();
    if (!success || !Array.isArray(result) || info?.page !== page) return null;
    // Pages returns newest deployments first. Stop at the prior UTC month.
    for (const row of result) {
      const time = Date.parse(row.created_on);
      if (!Number.isFinite(time) || time > previous || !row.id) return null;
      previous = time;
      const key = new Date(time).toISOString().slice(0, 7);
      if (key < month) return ids.size;
      if (key === month) ids.add(row.id);
    }
    if (page >= info.total_pages || !result.length) return ids.size;
  }
  return null;
}

export async function cloudflareUsage(env) {
  const account = env.ANALYTICS_ACCOUNT_ID;
  const token = env.ANALYTICS_TOKEN;
  if (!account || !token) return { configured: false };
  const end = new Date().toISOString().slice(0, 19) + "Z";
  const start = end.slice(0, 10) + "T00:00:00Z";
  const pages = monthlyDeployments(account, token, end).catch(() => null);
  try {
    const response = await fetch("https://api.cloudflare.com/client/v4/graphql", {
      method: "POST",
      headers: { Authorization: "Bearer " + token, "Content-Type": "application/json" },
      body: JSON.stringify({ query, variables: { account, start, end } }),
      signal: AbortSignal.timeout(10000),
      redirect: "error",
    });
    if (!response.ok) throw new Error();
    const result = await response.json();
    const data = result.data?.viewer?.accounts?.[0];
    if (result.errors?.length || !data) throw new Error();
    function count(group, field) {
      if (!Array.isArray(group)) throw new Error();
      if (!group.length) return 0;
      const value = group[0]?.sum?.[field];
      if (!Number.isFinite(value) || value < 0) throw new Error();
      return value;
    }
    return {
      configured: true, end, pages: await pages,
      requests: count(data.workers, "requests"),
      reads: count(data.d1, "rowsRead"),
      writes: count(data.d1, "rowsWritten"),
    };
  } catch {
    return { configured: true, end, pages: await pages, analyticsUnavailable: true };
  }
}
