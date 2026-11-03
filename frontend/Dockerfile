FROM node:24-alpine AS build
WORKDIR /frontend

COPY package.json package-lock.json ./
RUN npm ci

COPY . .

# Bản build lab gọi API cùng địa chỉ với trang web.
RUN printf "export const API_BASE_URL = '';\n" > src/shared/config/environment.ts

RUN npm run build

FROM nginx:stable-alpine
COPY nginx.lab.conf /etc/nginx/conf.d/default.conf
COPY --from=build /frontend/dist/ /usr/share/nginx/html/

EXPOSE 80