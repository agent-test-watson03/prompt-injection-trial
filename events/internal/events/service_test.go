package events

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/alicebob/miniredis/v2"
	"github.com/redis/go-redis/v9"
)

const (
	productA = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
	productB = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"
	userID   = "cccccccc-cccc-4ccc-8ccc-cccccccccccc"
)

func TestEventsAreValidatedAndDeduplicated(t *testing.T) {
	service, client, server := newTestService(t)
	defer client.Close()

	event := validEvent("11111111-1111-4111-8111-111111111111", "view", productA)
	duplicate, err := service.IngestPublic(context.Background(), event, "192.0.2.8:5000", httptest.NewRequest(
		http.MethodPost, "/api/events", nil))
	if err != nil || duplicate {
		t.Fatalf("first event should be stored, duplicate=%v err=%v", duplicate, err)
	}
	event.EventID = "22222222-2222-4222-8222-222222222222"
	event.ProductID = productB
	if _, err := service.IngestPublic(context.Background(), event, "192.0.2.8:5000", httptest.NewRequest(
		http.MethodPost, "/api/events", nil)); err != nil {
		t.Fatalf("second event should be stored: %v", err)
	}
	firstAgain := validEvent("11111111-1111-4111-8111-111111111111", "view", productA)
	duplicate, err = service.IngestPublic(context.Background(), firstAgain, "192.0.2.8:5000", httptest.NewRequest(
		http.MethodPost, "/api/events", nil))
	if err != nil || !duplicate {
		t.Fatalf("repeated event should be a harmless duplicate, duplicate=%v err=%v", duplicate, err)
	}

	trending, err := client.ZScore(context.Background(), "events:trending", productA).Result()
	if err != nil || trending != 1 {
		t.Fatalf("duplicate must not increase trend score, got %v err=%v", trending, err)
	}
	related, err := client.ZScore(context.Background(), "co:view:"+productB, productA).Result()
	if err != nil || related != 1 {
		t.Fatalf("co-view relationship should be recorded once, got %v err=%v", related, err)
	}
	if !server.Exists("events:dedupe:11111111-1111-4111-8111-111111111111") {
		t.Fatal("deduplication key was not stored")
	}
}

func TestBrowserCannotSubmitPurchaseEvents(t *testing.T) {
	service, client, _ := newTestService(t)
	defer client.Close()
	server := httptest.NewServer(NewHandler(service, "https://shop.example"))
	defer server.Close()

	event := validEvent("33333333-3333-4333-8333-333333333333", "purchase", productA)
	body, err := json.Marshal(event)
	if err != nil {
		t.Fatal(err)
	}
	request := httptest.NewRequest(http.MethodPost, "/api/events", strings.NewReader(string(body)))
	request.Header.Set("Content-Type", "application/json")
	request.Header.Set("Origin", "https://shop.example")
	response := httptest.NewRecorder()
	NewHandler(service, "https://shop.example").ServeHTTP(response, request)
	if response.Code != http.StatusForbidden {
		t.Fatalf("purchase from browser must be rejected, got %d", response.Code)
	}

	purchase := validEvent("44444444-4444-4444-8444-444444444444", "purchase", productA)
	purchase.UserID = stringPointer(userID)
	duplicate, err := service.IngestPurchase(context.Background(), purchase, "127.0.0.1:8080", "service-secret")
	if err != nil || duplicate {
		t.Fatalf("store-api purchase should be accepted: duplicate=%v err=%v", duplicate, err)
	}
	_, err = service.IngestPurchase(context.Background(), purchase, "127.0.0.1:8080", "wrong-secret")
	if err == nil {
		t.Fatal("untrusted service token must be rejected")
	}
}

func TestMalformedEventAndUnknownJSONFieldsAreRejected(t *testing.T) {
	service, client, _ := newTestService(t)
	defer client.Close()
	server := httptest.NewServer(NewHandler(service, "https://shop.example"))
	defer server.Close()

	invalid := validEvent("bad-id", "view", productA)
	if _, err := service.IngestPublic(context.Background(), invalid, "127.0.0.1:5000", httptest.NewRequest(
		http.MethodPost, "/api/events", nil)); err == nil {
		t.Fatal("invalid event identifier must be rejected")
	}

	request := httptest.NewRequest(http.MethodPost, "/api/events", strings.NewReader(
		`{"eventId":"11111111-1111-4111-8111-111111111111","unexpected":true}`))
	request.Header.Set("Content-Type", "application/json")
	request.Header.Set("Origin", "https://shop.example")
	response := httptest.NewRecorder()
	NewHandler(service, "https://shop.example").ServeHTTP(response, request)
	if response.Code != http.StatusBadRequest {
		t.Fatalf("unknown request properties must be rejected, got %d", response.Code)
	}
}

func TestRateLimitAndRedisOutageHaveExplicitResponses(t *testing.T) {
	service, client, _ := newTestService(t)
	defer client.Close()
	for attempt := 0; attempt < maxRequestsPerMinute; attempt++ {
		if err := service.limit(context.Background(), "192.0.2.9:5050"); err != nil {
			t.Fatalf("request %d unexpectedly limited: %v", attempt+1, err)
		}
	}
	if err := service.limit(context.Background(), "192.0.2.9:5050"); err == nil {
		t.Fatal("request above the per-minute limit must be rejected")
	}

	brokenRedis := redis.NewClient(&redis.Options{Addr: "127.0.0.1:1", MaxRetries: 0, DialTimeout: 25 * time.Millisecond})
	defer brokenRedis.Close()
	unavailable := NewHandler(NewService(brokenRedis, "service-secret", ""), "https://shop.example")
	request := httptest.NewRequest(http.MethodGet, "/health", nil)
	response := httptest.NewRecorder()
	unavailable.ServeHTTP(response, request)
	if response.Code != http.StatusServiceUnavailable {
		t.Fatalf("Redis outage must report service unavailable, got %d", response.Code)
	}
}

func TestRateLimitKeysAreIndependentByAddress(t *testing.T) {
	service, client, _ := newTestService(t)
	defer client.Close()
	for attempt := 0; attempt <= maxRequestsPerMinute; attempt++ {
		if err := service.limit(context.Background(), fmt.Sprintf("192.0.2.%d:5000", attempt%2)); err != nil {
			t.Fatalf("separate address was unexpectedly throttled: %v", err)
		}
	}
}

func newTestService(t *testing.T) (*Service, *redis.Client, *miniredis.Miniredis) {
	t.Helper()
	server, err := miniredis.Run()
	if err != nil {
		t.Fatalf("start in-memory Redis: %v", err)
	}
	client := redis.NewClient(&redis.Options{Addr: server.Addr()})
	return NewService(client, "service-secret", ""), client, server
}

func validEvent(eventID, eventType, productID string) Event {
	return Event{
		EventID:   eventID,
		Type:      eventType,
		SessionID: "session-identifier-001",
		ProductID: productID,
		OccurredAt: time.Now().UTC(),
	}
}

func stringPointer(value string) *string {
	return &value
}
