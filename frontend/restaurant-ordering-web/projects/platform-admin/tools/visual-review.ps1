Set-Location (Resolve-Path (Join-Path $PSScriptRoot '../../..'))
$ErrorActionPreference='Stop'
$env:NG_CLI_ANALYTICS='false'
$root=Join-Path $env:TEMP ('restaurant-platform-design-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $root | Out-Null
$root
$entry='projects/platform-admin/src/design-preview-entry.ts'
if(Test-Path $entry){throw 'A preview entry already exists'}
$entryResolved=[IO.Path]::GetFullPath((Join-Path (Get-Location).Path $entry))
@'
import { Component } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { PlatformDesignFixture } from './app/shared/design/platform-ui.fixture';

const params = new URLSearchParams(location.search);
const lang = params.get('lang') === 'ar' ? 'ar' : 'en';
document.documentElement.dir = lang === 'ar' ? 'rtl' : 'ltr';
document.documentElement.lang = lang;
document.documentElement.dataset['theme'] = params.get('theme') || 'system';

@Component({
  selector: 'platform-root',
  imports: [PlatformDesignFixture],
  template: '<platform-design-fixture [language]="lang" />',
})
class Preview { protected readonly lang = lang; }
void bootstrapApplication(Preview);
'@ | Set-Content -LiteralPath $entry -Encoding utf8
try {
  npm.cmd run build -- platform-admin --browser $entry --optimization=false --output-path (Join-Path $root 'build')
  if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
} finally { Remove-Item -LiteralPath $entryResolved }
@'

import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
const root=process.argv[2];
const types={'.html':'text/html','.css':'text/css','.js':'text/javascript','.woff2':'font/woff2'};
http.createServer((req,res)=>{
 const url=new URL(req.url,'http://localhost');
 const file=path.resolve(root,'.'+(url.pathname==='/'?'/index.html':url.pathname));
 if(!file.startsWith(root+path.sep)||!fs.existsSync(file)){res.writeHead(404).end();return;}
 res.writeHead(200,{'Content-Type':types[path.extname(file)]||'application/octet-stream','Content-Security-Policy':"default-src 'self'; style-src 'self' 'unsafe-inline'"});
 fs.createReadStream(file).pipe(res);
}).listen(49363,'127.0.0.1');

'@ | Set-Content (Join-Path $root 'server.mjs') -Encoding utf8
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'visual-review.mjs') -Destination (Join-Path $root 'check.mjs')
if([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -in 49363,49364){throw 'Preview ports are already in use'}
$profile=Join-Path $root 'chrome'
$serverArgs='"'+(Join-Path $root 'server.mjs')+'" "'+(Join-Path $root 'build/browser')+'"'
$node=Start-Process node.exe -ArgumentList $serverArgs -PassThru -WindowStyle Hidden
try {
  $chromeArgs='--headless=new --no-first-run --no-default-browser-check --remote-debugging-address=127.0.0.1 --remote-debugging-port=49364 --user-data-dir="'+$profile+'" about:blank'
  $chrome=Start-Process 'C:/Program Files/Google/Chrome/Application/chrome.exe' -ArgumentList $chromeArgs -PassThru -WindowStyle Hidden
  try {
    node (Join-Path $root 'check.mjs') $root
    if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
    Get-ChildItem $root -Filter '*.png' | Select-Object Name,Length
  } finally {if(!$chrome.HasExited){Stop-Process -InputObject $chrome -Force}}
} finally {if(!$node.HasExited){Stop-Process -InputObject $node -Force}}
