FROM node:20-alpine AS dependencies
WORKDIR /app

COPY package.json package-lock.json ./
RUN npm ci

FROM dependencies AS dev
COPY . .
CMD ["npm", "run", "dev", "--", "--host", "0.0.0.0", "--port", "5173"]

FROM dependencies AS build
ARG VITE_API_BASE_URL
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL

COPY . .
# Готовые .gz для gzip_static: nginx не сжимает их на каждый запрос
RUN npm run build \
    && find dist -type f \( -name '*.js' -o -name '*.css' -o -name '*.html' -o -name '*.svg' -o -name '*.json' \) -size +1k -exec gzip -9 -k {} \;

FROM nginx:1.27-alpine AS runtime
# Адрес API нужен для CSP connect-src (см. nginx/15-csp-connect-src.envsh)
ARG VITE_API_BASE_URL
ENV API_BASE_URL=$VITE_API_BASE_URL \
    NGINX_ENVSUBST_FILTER=^CSP_
COPY nginx/templates/ /etc/nginx/templates/
COPY --chmod=755 nginx/15-csp-connect-src.envsh /docker-entrypoint.d/15-csp-connect-src.envsh
RUN rm -f /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html

EXPOSE 80
CMD ["nginx", "-g", "daemon off;"]
