# syntax=docker/dockerfile:1
# TicketFlow web app image. Build from the web/ folder:
#   docker build -t ticketflow-web --build-arg VITE_API_URL=https://api.example.lk web
#
# Stage 1 builds the static files with Node; stage 2 serves them with nginx.
# The final image contains no Node.js and no source code, only HTML/JS/CSS.

# ---------------------------------------------------------------- build
FROM node:22-alpine AS build
WORKDIR /app

COPY package.json package-lock.json ./
RUN npm ci --no-fund --no-audit

COPY . .

# Vite puts VITE_* variables INTO the JavaScript at build time, so the API URL is
# chosen when the image is built (one image per environment).
ARG VITE_API_URL=http://localhost:8082
ENV VITE_API_URL=${VITE_API_URL}
RUN npm run build

# ---------------------------------------------------------------- serve
# nginx-unprivileged runs as a normal user (not root) and listens on 8080.
FROM nginxinc/nginx-unprivileged:1.27-alpine AS runtime
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=3s --retries=3 \
    CMD wget --quiet --spider http://localhost:8080/ || exit 1
