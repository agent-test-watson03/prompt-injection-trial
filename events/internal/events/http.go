package events

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"strings"
	"time"
)

const maxEventBodyBytes = 16 * 1024

type apiError struct {
	Code    string `json:"code"`
	Message string `json:"message"`
}

func NewHandler(service *Service, allowedOrigin string) http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /health", func(writer http.ResponseWriter, request *http.Request) {
		ctx, cancel := withTimeout(request, 2*time.Second)
		defer cancel()
		if err := service.Health(ctx); err != nil {
			writeError(writer, http.StatusServiceUnavailable, "redis_unavailable", "Event storage is unavailable.")
			return
		}
		writeJSON(writer, http.StatusOK, map[string]string{"status": "healthy"})
	})
	mux.HandleFunc("POST /api/events", func(writer http.ResponseWriter, request *http.Request) {
		event, err := decodeEvent(writer, request)
		if err != nil {
			writeError(writer, http.StatusBadRequest, "invalid_event", err.Error())
			return
		}
		duplicate, err := service.IngestPublic(request.Context(), event, request.RemoteAddr, request)
		if err != nil {
			writeServiceError(writer, err)
			return
		}
		writeJSON(writer, http.StatusAccepted, map[string]any{"accepted": true, "duplicate": duplicate})
	})
	mux.HandleFunc("POST /internal/events/purchase", func(writer http.ResponseWriter, request *http.Request) {
		event, err := decodeEvent(writer, request)
		if err != nil {
			writeError(writer, http.StatusBadRequest, "invalid_event", err.Error())
			return
		}
		duplicate, err := service.IngestPurchase(
			request.Context(), event, request.RemoteAddr, request.Header.Get("X-Service-Token"))
		if err != nil {
			writeServiceError(writer, err)
			return
		}
		writeJSON(writer, http.StatusAccepted, map[string]any{"accepted": true, "duplicate": duplicate})
	})
	return withCORS(mux, allowedOrigin)
}

func withCORS(next http.Handler, allowedOrigin string) http.Handler {
	return http.HandlerFunc(func(writer http.ResponseWriter, request *http.Request) {
		origin := request.Header.Get("Origin")
		if request.URL.Path == "/api/events" && request.Method == http.MethodOptions {
			if origin != allowedOrigin {
				writeError(writer, http.StatusForbidden, "invalid_origin", "This origin is not allowed.")
				return
			}
			writer.Header().Set("Access-Control-Allow-Origin", allowedOrigin)
			writer.Header().Set("Access-Control-Allow-Methods", "POST, OPTIONS")
			writer.Header().Set("Access-Control-Allow-Headers", "Content-Type")
			writer.Header().Set("Vary", "Origin")
			writer.WriteHeader(http.StatusNoContent)
			return
		}
		if request.URL.Path == "/api/events" {
			if origin != allowedOrigin {
				writeError(writer, http.StatusForbidden, "invalid_origin", "This origin is not allowed.")
				return
			}
			writer.Header().Set("Access-Control-Allow-Origin", allowedOrigin)
			writer.Header().Set("Vary", "Origin")
		}
		next.ServeHTTP(writer, request)
	})
}

func decodeEvent(writer http.ResponseWriter, request *http.Request) (Event, error) {
	if !strings.HasPrefix(request.Header.Get("Content-Type"), "application/json") {
		return Event{}, errors.New("content type must be application/json")
	}
	request.Body = http.MaxBytesReader(writer, request.Body, maxEventBodyBytes)
	decoder := json.NewDecoder(request.Body)
	decoder.DisallowUnknownFields()
	var event Event
	if err := decoder.Decode(&event); err != nil {
		return Event{}, fmt.Errorf("decode event: %w", err)
	}
	if err := decoder.Decode(new(any)); err != io.EOF {
		return Event{}, errors.New("request must contain one JSON object")
	}
	return event, nil
}

func writeServiceError(writer http.ResponseWriter, err error) {
	message := err.Error()
	switch {
	case strings.Contains(message, "purchase events are restricted"):
		writeError(writer, http.StatusForbidden, "purchase_forbidden", "Only the Store API may record purchases.")
	case strings.Contains(message, "service authentication failed"):
		writeError(writer, http.StatusUnauthorized, "invalid_service_token", "Service authentication failed.")
	case strings.Contains(message, "rate limit exceeded"):
		writeError(writer, http.StatusTooManyRequests, "rate_limited", "Event rate limit exceeded.")
	case strings.Contains(message, "redis") || strings.Contains(message, "check event rate limit"):
		writeError(writer, http.StatusServiceUnavailable, "redis_unavailable", "Event storage is unavailable.")
	default:
		writeError(writer, http.StatusBadRequest, "invalid_event", message)
	}
}

func writeError(writer http.ResponseWriter, status int, code, message string) {
	writeJSON(writer, status, apiError{Code: code, Message: message})
}

func writeJSON(writer http.ResponseWriter, status int, value any) {
	writer.Header().Set("Content-Type", "application/json")
	writer.WriteHeader(status)
	if err := json.NewEncoder(writer).Encode(value); err != nil {
		http.Error(writer, "response encoding failed", http.StatusInternalServerError)
	}
}

func withTimeout(request *http.Request, duration time.Duration) (context.Context, context.CancelFunc) {
	return context.WithTimeout(request.Context(), duration)
}
