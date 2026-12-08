import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import postcss from 'postcss';
import { compile } from 'sass';

const source = new URL('../projects/platform-admin/src/', import.meta.url);
const css = path => postcss.parse(compile(fileURLToPath(new URL(path, source))).css);

function properties(rule) {
  assert.ok(rule, 'Expected a matching CSS rule');
  return Object.fromEntries(rule.nodes.filter(node => node.type === 'decl')
    .map(node => [node.prop, node.value]));
}

function luminance(hex) {
  assert.match(hex, /^#[\da-f]{6}$/i);
  const [red, green, blue] = hex.slice(1).match(/../g).map(channel => {
    const srgb = Number.parseInt(channel, 16) / 255;
    return srgb <= 0.04045 ? srgb / 12.92 : ((srgb + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
}

const tokens = css('styles/_tokens.scss');
const light = properties(tokens.nodes.find(node => node.selector === ':root'));
const explicitDark = properties(tokens.nodes.find(node => node.selector === ':root[data-theme=dark]'));
const darkMedia = tokens.nodes.find(node => node.name === 'media' && node.params === '(prefers-color-scheme: dark)');
const systemDark = properties(darkMedia?.nodes.find(node => node.selector === ':root:not([data-theme=light])'));
const dashboard = css('app/features/dashboard/dashboard-page.scss');
const panel = properties(dashboard.nodes.find(node => node.selector === '.dashboard-unavailable'));

function resolve(value, palette) {
  const token = /^var\((--[\w-]+)\)$/.exec(value)?.[1];
  return token ? resolve(palette[token], palette) : value;
}

for (const [mode, overrides] of Object.entries({ light: {}, dark: explicitDark, 'system dark': systemDark })) {
  const palette = { ...light, ...overrides };
  const foreground = luminance(resolve(panel.color, palette));
  const background = luminance(resolve(panel.background, palette));
  const contrast = (Math.max(foreground, background) + 0.05) / (Math.min(foreground, background) + 0.05);
  assert.ok(contrast >= 4.5, `${mode}: dashboard panel contrast is ${contrast.toFixed(3)}:1`);
  console.log(`${mode}: dashboard panel contrast is ${contrast.toFixed(3)}:1`);
}
