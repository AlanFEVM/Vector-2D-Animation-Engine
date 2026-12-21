export function onRequest({ request, env }) {
  return env.PORTAL.fetch(request);
}
