package main

import (
	"bufio"
	"context"
	"crypto/subtle"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"os"
	"os/signal"
	"syscall"
	"time"
)

type EventServer struct {
	redis        *RedisClient
	internalKey  string
	allowedOrigin string
	logger       *slog.Logger
}

func NewEventServer(redis *RedisClient, internalKey, allowedOrigin string, logger *slog.Logger) *EventServer {
	return &EventServer{redis: redis, internalKey: internalKey, allowedOrigin: allowedOrigin, logger: logger}
}

func (server *EventServer) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /health", server.health)
	mux.HandleFunc("POST /v1/events", server.accept)
	mux.HandleFunc("GET /v1/events/stream", server.stream)
	mux.HandleFunc("POST /v1/internal/seed", server.seed)
	return server.cors(mux)
}

func (server *EventServer) health(writer http.ResponseWriter, request *http.Request) {
	ctx, cancel := context.WithTimeout(request.Context(), time.Second)
	defer cancel()
	if err := server.redis.Ping(ctx); err != nil {
		http.Error(writer, `{"status":"degraded","redis":"unavailable"}`, http.StatusServiceUnavailable)
		return
	}
	writeJSON(writer, http.StatusOK, map[string]string{"status": "ok", "redis": "available"})
}

func (server *EventServer) accept(writer http.ResponseWriter, request *http.Request) {
	if !server.authorized(request) {
		http.Error(writer, `{"title":"Service access denied","status":403}`, http.StatusForbidden)
		return
	}
	var event ActivityEvent
	if err := decodeJSON(writer, request, &event, 64*1024); err != nil {
		writeProblem(writer, http.StatusBadRequest, "Invalid event", "The event payload is invalid.")
		return
	}
	if err := event.Validate(time.Now().UTC()); err != nil {
		writeProblem(writer, http.StatusBadRequest, "Invalid event", err.Error())
		return
	}
	if event.Type == "purchase" && request.Header.Get("X-Event-Source") != "store-api" {
		writeProblem(writer, http.StatusForbidden, "Purchase events are internal", "Only store-api may submit purchases.")
		return
	}
	server.storeEvent(writer, request, event, false)
}

func (server *EventServer) seed(writer http.ResponseWriter, request *http.Request) {
	if !server.authorized(request) || request.Header.Get("X-Event-Source") != "store-api" {
		writeProblem(writer, http.StatusForbidden, "Service access denied", "Only store-api may seed activity.")
		return
	}
	var events []ActivityEvent
	if err := decodeJSON(writer, request, &events, 5*1024*1024); err != nil || len(events) == 0 || len(events) > 5000 {
		writeProblem(writer, http.StatusBadRequest, "Invalid seed batch", "Send between 1 and 5,000 valid events.")
		return
	}
	accepted := 0
	duplicates := 0
	for _, event := range events {
		if err := event.Validate(time.Now().UTC()); err != nil {
			writeProblem(writer, http.StatusBadRequest, "Invalid seed event", err.Error())
			return
		}
		result, err := server.redis.Accept(request.Context(), event, true)
		if err != nil {
			server.logger.Error("could not seed event", "error", err)
			writeProblem(writer, http.StatusServiceUnavailable, "Event store unavailable", "Retry seeding after Redis recovers.")
			return
		}
		if result == 0 {
			duplicates++
		} else if result == 1 {
			accepted++
		}
	}
	writeJSON(writer, http.StatusAccepted, map[string]int{"accepted": accepted, "duplicates": duplicates})
}

func (server *EventServer) storeEvent(writer http.ResponseWriter, request *http.Request, event ActivityEvent, skipRateLimit bool) {
	result, err := server.redis.Accept(request.Context(), event, skipRateLimit)
	if err != nil {
		server.logger.Error("could not store activity event", "eventId", event.ID, "error", err)
		writeProblem(writer, http.StatusServiceUnavailable, "Event store unavailable", "Try again shortly.")
		return
	}
	if result == -1 {
		writeProblem(writer, http.StatusTooManyRequests, "Too many events", "This session exceeded the event rate limit.")
		return
	}
	writeJSON(writer, http.StatusAccepted, map[string]any{"accepted": result == 1, "duplicate": result == 0})
}

func (server *EventServer) stream(writer http.ResponseWriter, request *http.Request) {
	if !server.authorized(request) {
		writeProblem(writer, http.StatusForbidden, "Service access denied", "Service access is required.")
		return
	}
	sessionID := request.URL.Query().Get("sessionId")
	if !sessionPattern.MatchString(sessionID) {
		writeProblem(writer, http.StatusBadRequest, "Invalid session", "sessionId must be 16–128 URL-safe characters.")
		return
	}
	connection, reader, err := server.redis.Subscribe(request.Context(), sessionID)
	if err != nil {
		server.logger.Error("could not subscribe to activity stream", "error", err)
		writeProblem(writer, http.StatusServiceUnavailable, "Event stream unavailable", "Try again shortly.")
		return
	}
	defer connection.Close()
	writer.Header().Set("Content-Type", "text/event-stream")
	writer.Header().Set("Cache-Control", "no-cache, no-transform")
	writer.Header().Set("Connection", "keep-alive")
	writer.Header().Set("X-Accel-Buffering", "no")
	writer.WriteHeader(http.StatusOK)
	_, _ = io.WriteString(writer, "retry: 1000\n: connected\n\n")
	flusher, canFlush := writer.(http.Flusher)
	if !canFlush {
		return
	}
	flusher.Flush()
	heartbeat := time.NewTicker(15 * time.Second)
	defer heartbeat.Stop()
	for {
		_ = connection.SetReadDeadline(time.Now().Add(15 * time.Second))
		type response struct {
			value any
			err   error
		}
		result := make(chan response, 1)
		go func() {
			value, readErr := readResponse(reader)
			result <- response{value: value, err: readErr}
		}()
		select {
		case <-request.Context().Done():
			return
		case <-heartbeat.C:
			_, _ = io.WriteString(writer, ": keepalive\n\n")
			flusher.Flush()
		case message := <-result:
			if message.err != nil {
				if networkError, ok := message.err.(net.Error); ok && networkError.Timeout() {
					continue
				}
				return
			}
			if err := writeSSE(writer, message.value); err != nil {
				return
			}
			flusher.Flush()
		}
	}
}

func (server *EventServer) cors(next http.Handler) http.Handler {
	return http.HandlerFunc(func(writer http.ResponseWriter, request *http.Request) {
		origin := request.Header.Get("Origin")
		if origin != "" && origin != server.allowedOrigin {
			writeProblem(writer, http.StatusForbidden, "Origin not allowed", "This origin is not allowed.")
			return
		}
		if origin == server.allowedOrigin {
			writer.Header().Set("Access-Control-Allow-Origin", origin)
			writer.Header().Set("Vary", "Origin")
			writer.Header().Set("Access-Control-Allow-Headers", "Content-Type, X-Internal-Key, X-Event-Source")
			writer.Header().Set("Access-Control-Allow-Methods", "GET, POST, OPTIONS")
		}
		if request.Method == http.MethodOptions {
			writer.WriteHeader(http.StatusNoContent)
			return
		}
		next.ServeHTTP(writer, request)
	})
}

func (server *EventServer) authorized(request *http.Request) bool {
	provided := request.Header.Get("X-Internal-Key")
	return len(provided) == len(server.internalKey) && server.internalKey != "" &&
		subtle.ConstantTimeCompare([]byte(provided), []byte(server.internalKey)) == 1
}

func decodeJSON(writer http.ResponseWriter, request *http.Request, target any, maximumBytes int64) error {
	request.Body = http.MaxBytesReader(writer, request.Body, maximumBytes)
	decoder := json.NewDecoder(request.Body)
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(target); err != nil {
		return err
	}
	if err := decoder.Decode(&struct{}{}); !errors.Is(err, io.EOF) {
		return fmt.Errorf("request must contain one JSON value")
	}
	return nil
}

func writeSSE(writer http.ResponseWriter, value any) error {
	message, ok := value.([]any)
	if !ok || len(message) != 3 {
		return nil
	}
	payload, ok := message[2].(string)
	if !ok {
		return nil
	}
	var event ActivityEvent
	if err := json.Unmarshal([]byte(payload), &event); err != nil {
		return err
	}
	if _, err := fmt.Fprintf(writer, "id: %s\ndata: %s\n\n", event.ID, payload); err != nil {
		return err
	}
	return nil
}

func writeJSON(writer http.ResponseWriter, status int, value any) {
	writer.Header().Set("Content-Type", "application/json")
	writer.WriteHeader(status)
	if err := json.NewEncoder(writer).Encode(value); err != nil {
		slog.Error("could not encode response", "error", err)
	}
}

func writeProblem(writer http.ResponseWriter, status int, title, detail string) {
	writer.Header().Set("Content-Type", "application/problem+json")
	writer.WriteHeader(status)
	if err := json.NewEncoder(writer).Encode(map[string]any{
		"type": "about:blank", "title": title, "status": status, "detail": detail,
	}); err != nil {
		slog.Error("could not encode problem response", "error", err)
	}
}

func main() {
	logger := slog.New(slog.NewJSONHandler(os.Stdout, nil))
	redisURL := os.Getenv("REDIS_URL")
	if redisURL == "" {
		redisURL = "redis://127.0.0.1:6379/0"
	}
	redisClient, err := NewRedisClient(redisURL)
	if err != nil {
		logger.Error("invalid Redis configuration", "error", err)
		os.Exit(1)
	}
	internalKey := os.Getenv("INTERNAL_SERVICE_KEY")
	if len(internalKey) < 32 {
		logger.Error("INTERNAL_SERVICE_KEY must contain at least 32 characters")
		os.Exit(1)
	}
	allowedOrigin := os.Getenv("ALLOWED_ORIGIN")
	if allowedOrigin == "" {
		allowedOrigin = "http://localhost:3000"
	}
	address := os.Getenv("EVENTS_ADDRESS")
	if address == "" {
		address = "127.0.0.1:9000"
	}
	server := &http.Server{
		Addr: address, Handler: NewEventServer(redisClient, internalKey, allowedOrigin, logger).Handler(),
		ReadHeaderTimeout: 5 * time.Second, IdleTimeout: 60 * time.Second,
	}
	shutdown, cancel := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer cancel()
	go func() {
		<-shutdown.Done()
		context, stop := context.WithTimeout(context.Background(), 5*time.Second)
		defer stop()
		if err := server.Shutdown(context); err != nil {
			logger.Error("graceful shutdown failed", "error", err)
		}
	}()
	logger.Info("event service listening", "address", address)
	if err := server.ListenAndServe(); err != nil && err != http.ErrServerClosed {
		logger.Error("event service stopped", "error", err)
		os.Exit(1)
	}
}

