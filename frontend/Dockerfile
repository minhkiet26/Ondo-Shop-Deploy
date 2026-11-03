FROM node:24-alpine AS build
WORKDIR /frontend

COPY package.json package-lock.json ./
RUN npm ci

COPY . .

ARG VITE_API_BASE_URL=""
ENV VITE_API_BASE_URL=${VITE_API_BASE_URL}

RUN npm run build

ARG RELEASE_SHA=local
RUN printf '{"commit":"%s"}\n' "$RELEASE_SHA" > dist/release.json

FROM nginx:stable-alpine
COPY nginx.lab.conf /etc/nginx/conf.d/default.conf
COPY --from=build /frontend/dist/ /usr/share/nginx/html/

EXPOSE 80