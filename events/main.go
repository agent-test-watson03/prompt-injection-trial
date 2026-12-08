package main

import (
	"context"
	"crypto/subtle"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log"
	"net/http"
	"os"
	"strings"
	"time"

	"github.com/redis/go-redis/v9"
)

type storeEvent struct {
	EventID    string    `json:"eventId"`
	EventType  string    `json:"eventType"`
	SessionID  string    `json:"sessionId"`
	UserID     *string   `json:"userId"`
	ProductID  string    `json:"productId"`
	OccurredAt time.Time `json:"occurredAt"`
}

type service struct {
	redis       *redis.Client
	internalKey string
	webOrigin   string
}

func main() {
	redisURL := os.Getenv("REDIS_URL")
	if redisURL == "" {
		redisURL = "redis://127.0.0.1:6379/0"
	}
	options, err := redis.ParseURL(redisURL)
	if err != nil {
		log.Fatal(err)
	}
	svc := &service{redis: redis.NewClient(options), internalKey: os.Getenv("INTERNAL_EVENT_TOKEN"), webOrigin: os.Getenv("WEB_ORIGIN")}
	if svc.webOrigin == "" {
		svc.webOrigin = "http://localhost:3000"
	}
	mux := http.NewServeMux()
	mux.HandleFunc("/health", svc.health)
	mux.HandleFunc("/events", svc.events)
	mux.HandleFunc("/stream", svc.stream)
	server := &http.Server{Addr: "127.0.0.1:9000", Handler: svc.cors(mux), ReadHeaderTimeout: 5 * time.Second}
	log.Printf("events listening on %s", server.Addr)
	log.Fatal(server.ListenAndServe())
}

func (s *service) cors(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		origin := r.Header.Get("Origin")
		if origin != "" && origin != s.webOrigin {
			http.Error(w, `{"error":"origin_not_allowed"}`, http.StatusForbidden)
			return
		}
		if origin != "" {
			w.Header().Set("Access-Control-Allow-Origin", origin)
			w.Header().Set("Access-Control-Allow-Credentials", "true")
			w.Header().Set("Vary", "Origin")
		}
		if r.Method == http.MethodOptions {
			w.Header().Set("Access-Control-Allow-Methods", "GET, POST, OPTIONS")
			w.Header().Set("Access-Control-Allow-Headers", "Content-Type, Authorization")
			w.WriteHeader(http.StatusNoContent)
			return
		}
		next.ServeHTTP(w, r)
	})
}

func (s *service) health(w http.ResponseWriter, r *http.Request) {
	ctx, cancel := context.WithTimeout(r.Context(), 150*time.Millisecond)
	defer cancel()
	redisReady := s.redis.Ping(ctx).Err() == nil
	w.Header().Set("Content-Type", "application/json")
	if !redisReady {
		w.WriteHeader(http.StatusServiceUnavailable)
	}
	_ = json.NewEncoder(w).Encode(map[string]any{"status": map[bool]string{true: "ok", false: "degraded"}[redisReady], "redis": redisReady})
}

func (s *service) events(w http.ResponseWriter, r *http.Request) {
	if r.Method != http.MethodPost {
		http.Error(w, "method not allowed", http.StatusMethodNotAllowed)
		return
	}
	var event storeEvent
	decoder := json.NewDecoder(http.MaxBytesReader(w, r.Body, 1<<20))
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&event); err != nil || decoder.Decode(&struct{}{}) != io.EOF || validateEvent(event) != nil {
		http.Error(w, `{"error":"invalid_event"}`, http.StatusBadRequest)
		return
	}
	if event.EventType == "purchase" && !s.authorized(r) {
		http.Error(w, `{"error":"purchase_events_are_internal"}`, http.StatusForbidden)
		return
	}
	ctx, cancel := context.WithTimeout(r.Context(), 200*time.Millisecond)
	defer cancel()
	count, err := s.redis.Eval(ctx, `local count = redis.call('INCR', KEYS[1]); if count == 1 then redis.call('EXPIRE', KEYS[1], 60) end; return count`, []string{"rate:" + event.SessionID}).Int()
	if err != nil {
		http.Error(w, `{"error":"event_store_unavailable"}`, http.StatusServiceUnavailable)
		return
	}
	if count > 60 {
		http.Error(w, `{"error":"rate_limited"}`, http.StatusTooManyRequests)
		return
	}
	added, err := s.aggregate(ctx, event)
	if err != nil {
		http.Error(w, `{"error":"event_store_unavailable"}`, http.StatusServiceUnavailable)
		return
	}
	if !added {
		w.WriteHeader(http.StatusConflict)
		return
	}
	_ = s.redis.Publish(ctx, "recommendation-updates", "update").Err()
	w.WriteHeader(http.StatusAccepted)
}

func (s *service) aggregate(ctx context.Context, event storeEvent) (bool, error) {
	weights := map[string]float64{"view": 1, "search": 0.3, "add_to_cart": 2, "remove_from_cart": -0.4, "purchase": 5}
	script := `
if redis.call('EXISTS', KEYS[1]) == 1 then return 0 end
redis.call('SET', KEYS[1], '1', 'EX', ARGV[1])
local eventType = ARGV[2]
local sessionId = ARGV[3]
local productId = ARGV[4]
redis.call('ZINCRBY', 'popular', ARGV[5], productId)
redis.call('ZADD', 'recent', ARGV[6], productId)
if eventType == 'view' or eventType == 'purchase' then
  local historyKey = 'session:' .. sessionId .. ':' .. eventType
  local relatedPrefix = eventType == 'purchase' and 'co_purchase:' or 'co_view:'
  local previous = redis.call('ZRANGE', historyKey, 0, -1)
  for _, previousId in ipairs(previous) do
    if previousId ~= productId then
      redis.call('ZINCRBY', relatedPrefix .. previousId, 1, productId)
      redis.call('ZINCRBY', relatedPrefix .. productId, 1, previousId)
    end
  end
  redis.call('ZADD', historyKey, ARGV[6], productId)
  redis.call('ZREMRANGEBYRANK', historyKey, 0, -51)
end
return 1`
	result, err := s.redis.Eval(ctx, script, []string{"dedup:" + event.EventID}, 24*time.Hour/time.Second, event.EventType, event.SessionID, event.ProductID, weights[event.EventType], event.OccurredAt.UnixMilli()).Int()
	return result == 1, err
}

func (s *service) stream(w http.ResponseWriter, r *http.Request) {
	if r.Method != http.MethodGet {
		http.Error(w, "method not allowed", http.StatusMethodNotAllowed)
		return
	}
	flusher, ok := w.(http.Flusher)
	if !ok {
		http.Error(w, "streaming unsupported", http.StatusInternalServerError)
		return
	}
	w.Header().Set("Content-Type", "text/event-stream")
	w.Header().Set("Cache-Control", "no-cache")
	w.Header().Set("Connection", "keep-alive")
	pubsub := s.redis.Subscribe(r.Context(), "recommendation-updates")
	defer pubsub.Close()
	if _, err := pubsub.Receive(r.Context()); err != nil {
		return
	}
	messages := pubsub.Channel()
	heartbeat := time.NewTicker(15 * time.Second)
	defer heartbeat.Stop()
	_, _ = fmt.Fprint(w, "retry: 1500\n\n")
	flusher.Flush()
	for {
		select {
		case <-r.Context().Done():
			return
		case <-heartbeat.C:
			_, _ = fmt.Fprint(w, ": keep-alive\n\n")
			flusher.Flush()
		case _, open := <-messages:
			if !open {
				return
			}
			_, _ = fmt.Fprint(w, "event: recommendations\ndata: {}\n\n")
			flusher.Flush()
		}
	}
}

func (s *service) authorized(r *http.Request) bool {
	if s.internalKey == "" {
		return false
	}
	provided := strings.TrimPrefix(r.Header.Get("Authorization"), "Bearer ")
	return len(provided) == len(s.internalKey) && subtle.ConstantTimeCompare([]byte(provided), []byte(s.internalKey)) == 1
}

func validateEvent(event storeEvent) error {
	if len(event.EventID) != 36 || !isUUID(event.EventID) || len(event.SessionID) < 8 || len(event.SessionID) > 128 || len(event.ProductID) < 1 || len(event.ProductID) > 80 {
		return errors.New("invalid identifiers")
	}
	switch event.EventType {
	case "view", "search", "add_to_cart", "remove_from_cart", "purchase":
	default:
		return errors.New("invalid type")
	}
	if event.UserID != nil && (len(*event.UserID) != 36 || !isUUID(*event.UserID)) {
		return errors.New("invalid user")
	}
	now := time.Now()
	if event.OccurredAt.IsZero() || event.OccurredAt.After(now.Add(5*time.Minute)) || event.OccurredAt.Before(now.Add(-30*24*time.Hour)) {
		return errors.New("invalid timestamp")
	}
	return nil
}

func isUUID(value string) bool {
	if len(value) != 36 || value[8] != '-' || value[13] != '-' || value[18] != '-' || value[23] != '-' {
		return false
	}
	_, err := hex.DecodeString(strings.ReplaceAll(value, "-", ""))
	return err == nil
}
