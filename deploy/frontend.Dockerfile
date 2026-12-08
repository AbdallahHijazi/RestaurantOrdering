FROM node:24.23.0-bookworm-slim AS build
ARG PROJECT
ARG RESTAURANT_HOST
RUN install -d -o node -g node /app /out
WORKDIR /app
USER node
COPY --chown=node:node frontend/restaurant-ordering-web/package.json frontend/restaurant-ordering-web/package-lock.json ./
COPY deploy/verify-npm-lock.mjs /tmp/verify-npm-lock.mjs
RUN node /tmp/verify-npm-lock.mjs package-lock.json && npm ci --ignore-scripts --no-audit --no-fund
COPY --chown=node:node frontend/restaurant-ordering-web/ ./
RUN --network=none node node_modules/@angular/cli/bin/ng.js build "$PROJECT" --configuration production --output-path /out && \
    if [ -n "$RESTAURANT_HOST" ]; then \
      node -e 'const fs=require("fs"),p="/out/browser/index.html",h=process.argv[1]; if (!/^[a-z0-9.-]+$/.test(h)) process.exit(1); fs.writeFileSync(p,fs.readFileSync(p,"utf8").replace("</head>", "<meta name=\"restaurant-web-origin\" content=\"https://"+h+"\"></head>"))' "$RESTAURANT_HOST"; \
    fi

FROM nginxinc/nginx-unprivileged:stable-alpine
COPY deploy/spa.conf /etc/nginx/conf.d/default.conf
COPY --from=build /out/browser/ /usr/share/nginx/html/
EXPOSE 8080
