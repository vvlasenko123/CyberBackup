FROM golang:1.26-alpine AS build

# Community MinIO is source-only; do not depend on the removed minio/minio image.
RUN CGO_ENABLED=0 GOBIN=/out go install -p=2 -trimpath -ldflags="-s -w" \
    github.com/minio/minio@RELEASE.2025-10-15T17-29-55Z

FROM alpine:3.23
RUN apk add --no-cache ca-certificates curl
COPY --from=build /out/minio /usr/local/bin/minio
COPY --from=build /go/pkg/mod/github.com/minio/minio@*/LICENSE /licenses/LICENSE

EXPOSE 9000 9001
VOLUME ["/data"]
ENTRYPOINT ["minio"]
CMD ["server", "/data", "--console-address", ":9001"]
