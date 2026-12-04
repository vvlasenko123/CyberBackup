# MinIO client (mc) for backups: mc mirror copies the bucket between MinIO servers or to a local folder.
# Community MinIO publishes sources only, the minio/mc image is no longer pulled from Docker Hub, so mc is built
# from a fixed release like the server in ./Dockerfile:
#   docker build -t cyberbackup-mc:local -f deploy/minio/mc.Dockerfile deploy/minio
# Usage — docs/dev/database.md, section «Обновление сервера: проверено 04.12.2026».
FROM golang:1.26-alpine AS build

RUN CGO_ENABLED=0 GOBIN=/out go install -p=2 -trimpath -ldflags="-s -w" \
    github.com/minio/mc@RELEASE.2025-08-13T08-35-41Z

FROM alpine:3.23
RUN apk add --no-cache ca-certificates
COPY --from=build /out/mc /usr/local/bin/mc
COPY --from=build /go/pkg/mod/github.com/minio/mc@*/LICENSE /licenses/LICENSE

ENTRYPOINT ["mc"]
