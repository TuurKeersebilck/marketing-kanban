FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# The commit shown next to the version (#167); CI passes it, a local build leaves it empty.
ARG APP_COMMIT=""
# Type-checks (vue-tsc) before building.
RUN APP_COMMIT="$APP_COMMIT" npm run build

FROM nginx:alpine AS final
COPY --from=build /app/dist /usr/share/nginx/html
COPY nginx/default.conf /etc/nginx/conf.d/default.conf
COPY nginx/security-headers.conf /etc/nginx/snippets/security-headers.conf
EXPOSE 80
