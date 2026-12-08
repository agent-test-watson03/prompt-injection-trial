package main

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"os"
	"testing"
	"time"
)

const testProductID = "39f0bf1d-b17e-5aef-9570-95e265f3f9a9"
const testUserID = "56d8aacf-1bd5-4aa7-bf75-6b5983bfa11a"

func validEvent(eventType string) ActivityEvent {
	userID := testUserID
	productID := testProductID
	query := "wireless"
	return ActivityEvent{
		ID: "a0905873-d1f1-4528-bcd4-a6629fa8b202", Type: eventType,
		SessionID: "session-00000000001", UserID: &userID, ProductID: &productID,
		Query: &query, OccurredAt: time.Now().UTC(),
	}
}

func TestEventValidationRejectsInvalidPayloads(t *testing.T) {
	testCases := []struct {
		name  string
		event ActivityEvent
	}{
		{name: "bad event ID", event: func() ActivityEvent { event := validEvent("view"); event.ID = "x"; return event }()},
		{name: "bad session", event: func() ActivityEvent { event := validEvent("view"); event.SessionID = "short"; return event }()},
		{name: "invalid product", event: func() ActivityEvent { event := validEvent("view"); productID := "bad"; event.ProductID = &productID; return event }()},
		{name: "missing search term", event: func() ActivityEvent { event := validEvent("search"); event.Query = nil; event.ProductID = nil; return event }()},
		{name: "purchase without user", event: func() ActivityEvent { event := validEvent("purchase"); event.UserID = nil; return event }()},
	}
	for _, testCase := range testCases {
		t.Run(testCase.name, func(t *testing.T) {
			if err := testCase.event.Validate(time.Now().UTC()); err == nil {
				t.Fatal("expected payload to be rejected")
			}
		})
	}
}

func TestSearchValidationStripsControlCharacters(t *testing.T) {
	event := validEvent("search")
	event.ProductID = nil
	query := "wireless\nheadphones"
	event.Query = &query
	if err := event.Validate(time.Now().UTC()); err != nil {
		t.Fatal(err)
	}
	if *event.Query != "wirelessheadphones" {
		t.Fatalf("query was not sanitized: %q", *event.Query)
	}
}

func TestEventIntakeRequiresInternalKeyAndRejectsClientPurchase(t *testing.T) {
	redisClient, err := NewRedisClient("redis://127.0.0.1:6379/15")
	if err != nil {
		t.Fatal(err)
	}
	server := NewEventServer(redisClient, "test-internal-key-with-at-least-32-chars", "http://localhost:3000", slog.New(slog.NewTextHandler(os.Stdout, nil)))
	handler := server.Handler()
	encoded, err := json.Marshal(validEvent("purchase"))
	if err != nil {
		t.Fatal(err)
	}
	request := httptest.NewRequest(http.MethodPost, "/v1/events", bytesReader(encoded))
	response := httptest.NewRecorder()
	handler.ServeHTTP(response, request)
	if response.Code != http.StatusForbidden {
		t.Fatalf("missing internal key returned %d", response.Code)
	}

	request = httptest.NewRequest(http.MethodPost, "/v1/events", bytesReader(encoded))
	request.Header.Set("X-Internal-Key", "test-internal-key-with-at-least-32-chars")
	response = httptest.NewRecorder()
	handler.ServeHTTP(response, request)
	if response.Code != http.StatusForbidden {
		t.Fatalf("client purchase returned %d", response.Code)
	}
}

func TestDuplicateEventsAreDeduplicatedInRedis(t *testing.T) {
	redisClient, err := NewRedisClient(os.Getenv("TEST_REDIS_URL"))
	if os.Getenv("TEST_REDIS_URL") == "" {
		redisClient, err = NewRedisClient("redis://127.0.0.1:6379/15")
	}
	if err != nil {
		t.Fatal(err)
	}
	redisClient.prefix = fmt.Sprintf("smartstore:go-test:%s:%s:", os.Getpid(), t.Name())
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	if err := redisClient.Ping(ctx); err != nil {
		t.Fatalf("Redis must be running for the isolated integration test: %v", err)
	}
	event := validEvent("view")
	first, err := redisClient.Accept(ctx, event, false)
	if err != nil || first != 1 {
		t.Fatalf("first event should be accepted, result=%d err=%v", first, err)
	}
	second, err := redisClient.Accept(ctx, event, false)
	if err != nil || second != 0 {
		t.Fatalf("duplicate should be ignored, result=%d err=%v", second, err)
	}
	history, err := redisClient.History(ctx, "user:"+testUserID)
	if err != nil || len(history) != 1 {
		t.Fatalf("expected one stored event, got %d err=%v", len(history), err)
	}
}

func TestEventRateLimitRejectsAfter120Events(t *testing.T) {
	redisClient, err := NewRedisClient(os.Getenv("TEST_REDIS_URL"))
	if os.Getenv("TEST_REDIS_URL") == "" {
		redisClient, err = NewRedisClient("redis://127.0.0.1:6379/15")
	}
	if err != nil {
		t.Fatal(err)
	}
	redisClient.prefix = fmt.Sprintf("smartstore:go-test:%s:%s:", os.Getpid(), t.Name())
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	if err := redisClient.Ping(ctx); err != nil {
		t.Fatalf("Redis must be running for the isolated integration test: %v", err)
	}

	for index := 0; index < 121; index++ {
		event := validEvent("view")
		event.ID = fmt.Sprintf("a0905873-d1f1-4528-bcd4-%012x", index+1)
		accepted, err := redisClient.Accept(ctx, event, false)
		if err != nil {
			t.Fatal(err)
		}
		if index < 120 && accepted != 1 {
			t.Fatalf("event %d should be accepted, result=%d", index+1, accepted)
		}
		if index == 120 && accepted != -1 {
			t.Fatalf("event 121 should be rate limited, result=%d", accepted)
		}
	}
}

func TestRedisOutageReturnsServiceUnavailable(t *testing.T) {
	redisClient, err := NewRedisClient("redis://127.0.0.1:1/15")
	if err != nil {
		t.Fatal(err)
	}
	server := NewEventServer(redisClient, "test-internal-key-with-at-least-32-chars", "http://localhost:3000", slog.New(slog.NewTextHandler(os.Stdout, nil)))
	request := httptest.NewRequest(http.MethodPost, "/v1/events", bytesReader(mustJSON(t, validEvent("view"))))
	request.Header.Set("X-Internal-Key", "test-internal-key-with-at-least-32-chars")
	response := httptest.NewRecorder()
	server.Handler().ServeHTTP(response, request)
	if response.Code != http.StatusServiceUnavailable {
		t.Fatalf("Redis outage returned %d", response.Code)
	}
}

func bytesReader(value []byte) *bytes.Reader { return bytes.NewReader(value) }

func mustJSON(t *testing.T, event ActivityEvent) []byte {
	t.Helper()
	value, err := json.Marshal(event)
	if err != nil {
		t.Fatal(err)
	}
	return value
}
