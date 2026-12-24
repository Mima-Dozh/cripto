FROM node:24-alpine AS build
WORKDIR /app/client
COPY client/package.json ./
RUN npm install --package-lock=false
COPY package.json /app/
COPY proto /app/proto
COPY client/generation ./generation
COPY client/src ./src
COPY client/public ./public
COPY client/tsconfig.json client/tsconfig.tools.json client/build.ts client/dev-server.ts client/network-config.ts ./
RUN npm run build
FROM nginx:stable-alpine
COPY client/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/client/dist /usr/share/nginx/html
