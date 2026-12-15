FROM node:24-alpine AS build
WORKDIR /client
COPY client/package.json client/package-lock.json ./
RUN npm ci
COPY client/src ./src
COPY client/public ./public
COPY client/tsconfig.json client/tsconfig.tools.json client/build.ts client/dev-server.ts client/network-config.ts ./
RUN npm run build
FROM nginx:stable-alpine
COPY client/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /client/dist /usr/share/nginx/html
