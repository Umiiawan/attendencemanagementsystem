// Remove bearer tokens, JWTs and access_token query values from generated test evidence.
// Test artifacts are committed to the repository; never persist a working session token there.
const JWT = /eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+/g;

function redactString(value) {
  return value
    .replace(/access_token=[^&\s"']+/gi, 'access_token=REDACTED')
    .replace(/Bearer\s+[A-Za-z0-9._-]+/gi, 'Bearer REDACTED')
    .replace(JWT, 'JWT_REDACTED');
}

export function redact(value) {
  if (typeof value === 'string') return redactString(value);
  if (Array.isArray(value)) return value.map(redact);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, redact(item)]));
  }
  return value;
}
