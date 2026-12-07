FROM golang:1.27-alpine AS build
WORKDIR /src
COPY go.mod ./
RUN go mod download
COPY . ./
RUN CGO_ENABLED=0 go build -trimpath -ldflags="-s -w" -o /events ./cmd/events

FROM gcr.io/distroless/static-debian12:nonroot
COPY --from=build /events /events
EXPOSE 8081
ENTRYPOINT ["/events"]
