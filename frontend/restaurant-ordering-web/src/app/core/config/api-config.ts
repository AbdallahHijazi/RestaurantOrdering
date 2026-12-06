/** Public Nginx provides the API and uploads on the same origin. */
export const API_BASE_URL = typeof location !== 'undefined' ? restaurantApiBaseUrl(location.hostname, location.port) : '';

export function restaurantApiBaseUrl(hostname: string, port: string): string {
  return ['localhost', '127.0.0.1'].includes(hostname) && ['', '4200'].includes(port)
    ? 'https://localhost:7167'
    : '';
}

/** The public menu stays on the customer-facing host, including when a QR is generated in the private console. */
export function publicRestaurantOrigin(): string {
  const fallback = typeof location !== 'undefined' ? location.origin : '';
  const value = typeof document !== 'undefined'
    ? document.querySelector<HTMLMetaElement>('meta[name="restaurant-web-origin"]')?.content
    : null;
  if (!value) return fallback;
  try {
    const parsed = new URL(value);
    return parsed.protocol === 'https:' && parsed.origin === value ? parsed.origin : fallback;
  } catch { return fallback; }
}
