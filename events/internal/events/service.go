package events

import (
	"context"
	"crypto/subtle"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"net/http"
	"net/url"
	"regexp"
	"strings"
	"time"

	"github.com/redis/go-redis/v9"
)

var (
	idPattern       = regexp.MustCompile(`^[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[1-8][a-fA-F0-9]{3}-[89aAbB][a-fA-F0-9]{3}-[a-fA-F0-9]{12}$`)
	sessionPattern  = regexp.MustCompile(`^[a-zA-Z0-9_-]{16,128}$`)
	recordEventLua  = `
if redis.call('SET', KEYS[1], '1', 'NX', 'EX', ARGV[1]) == false then return 0 end
redis.call('XADD', KEYS[2], 'MAXLEN', '~', ARGV[2], '*', 'event', ARGV[3])
redis.call('ZINCRBY', KEYS[3], ARGV[4], ARGV[5])
local previous = redis.call('SMEMBERS', KEYS[4])
for _, other in ipairs(previous) do
  if other ~= ARGV[5] then
    redis.call('ZINCRBY', ARGV[6] .. ARGV[5], ARGV[7], other)
    redis.call('ZINCRBY', ARGV[6] .. other, ARGV[7], ARGV[5])
  end
end
redis.call('SADD', KEYS[4], ARGV[5])
redis.call('EXPIRE', KEYS[4], ARGV[8])
return 1`
	rateLimitLua = `
local count = redis.call('INCR', KEYS[1])
if count == 1 then redis.call('EXPIRE', KEYS[1], ARGV[1]) end
return count`
)

const (
	eventLifetimeSeconds = 30 * 24 * 60 * 60
	maxEventsInStream    = "50000"
	maxRequestsPerMinute = 120
)

type Event struct {
	EventID    string    `json:"eventId"`
	Type       string    `json:"type"`
	SessionID  string    `json:"sessionId"`
	UserID     *string   `json:"userId"`
	ProductID  string    `json:"productId"`
	OccurredAt time.Time `json:"occurredAt"`
}

type Service struct {
	redisClient redis.UniversalClient
	serviceToken string
	storeAPIURL string
	httpClient  *http.Client
}

func NewService(client redis.UniversalClient, serviceToken, storeAPIURL string) *Service {
	return &Service{
		redisClient:  client,
		serviceToken: serviceToken,
		storeAPIURL:  strings.TrimRight(storeAPIURL, "/"),
		httpClient:  &http.Client{Timeout: 250 * time.Millisecond},
	}
}

func (service *Service) Health(ctx context.Context) error {
	if service.redisClient == nil {
		return errors.New("redis client is not configured")
	}
	return service.redisClient.Ping(ctx).Err()
}

func (service *Service) IngestPublic(
	ctx context.Context,
	event Event,
	remoteAddress string,
	request *http.Request,
) (bool, error) {
	if event.Type == "purchase" {
		return false, errors.New("purchase events are restricted to the store API")
	}
	if err := validateEvent(event); err != nil {
		return false, err
	}
	event.UserID = service.resolveUserID(ctx, request)
	return service.record(ctx, event, remoteAddress)
}

func (service *Service) IngestPurchase(
	ctx context.Context,
	event Event,
	remoteAddress string,
	token string,
) (bool, error) {
	if !service.validServiceToken(token) {
		return false, errors.New("service authentication failed")
	}
	if event.Type != "purchase" || event.UserID == nil || !idPattern.MatchString(*event.UserID) {
		return false, errors.New("trusted purchase event requires a valid user and product")
	}
	if err := validateEvent(event); err != nil {
		return false, err
	}
	return service.record(ctx, event, remoteAddress)
}

func validateEvent(event Event) error {
	if !idPattern.MatchString(event.EventID) || !idPattern.MatchString(event.ProductID) ||
		!sessionPattern.MatchString(event.SessionID) {
		return errors.New("event, product, or session identifier is invalid")
	}
	if event.Type != "view" && event.Type != "search" && event.Type != "add_to_cart" &&
		event.Type != "remove_from_cart" && event.Type != "purchase" {
		return errors.New("event type is not supported")
	}
	now := time.Now().UTC()
	if event.OccurredAt.IsZero() || event.OccurredAt.After(now.Add(2*time.Minute)) ||
		event.OccurredAt.Before(now.Add(-30*24*time.Hour)) {
		return errors.New("event timestamp is outside the accepted window")
	}
	if event.UserID != nil && !idPattern.MatchString(*event.UserID) {
		return errors.New("user identifier is invalid")
	}
	return nil
}

func (service *Service) record(ctx context.Context, event Event, remoteAddress string) (bool, error) {
	if err := service.limit(ctx, remoteAddress); err != nil {
		return false, err
	}
	encoded, err := json.Marshal(event)
	if err != nil {
		return false, fmt.Errorf("encode event: %w", err)
	}
	signalWeight, relatedPrefix := weights(event.Type)
	identity := event.SessionID
	if event.UserID != nil {
		identity = *event.UserID
	}
	relationKey := "events:view-session:" + identity
	if event.Type == "purchase" {
		relationKey = "events:purchase-user:" + identity
	}
	result, err := service.redisClient.Eval(ctx, recordEventLua,
		[]string{
			"events:dedupe:" + event.EventID,
			"events:stream",
			"events:trending",
			relationKey,
		},
		eventLifetimeSeconds,
		maxEventsInStream,
		string(encoded),
		signalWeight,
		event.ProductID,
		relatedPrefix,
		1,
		eventLifetimeSeconds,
	).Int()
	if err != nil {
		return false, fmt.Errorf("record event in redis: %w", err)
	}
	return result == 0, nil
}

func (service *Service) limit(ctx context.Context, remoteAddress string) error {
	clientIP, _, err := net.SplitHostPort(remoteAddress)
	if err != nil {
		clientIP = remoteAddress
	}
	window := time.Now().UTC().Format("200601021504")
	count, err := service.redisClient.Eval(ctx, rateLimitLua,
		[]string{"events:rate:" + clientIP + ":" + window}, 70).Int()
	if err != nil {
		return fmt.Errorf("check event rate limit: %w", err)
	}
	if count > maxRequestsPerMinute {
		return errors.New("event rate limit exceeded")
	}
	return nil
}

func (service *Service) validServiceToken(token string) bool {
	if service.serviceToken == "" || token == "" {
		return false
	}
	return subtle.ConstantTimeCompare([]byte(service.serviceToken), []byte(token)) == 1
}

func (service *Service) resolveUserID(ctx context.Context, request *http.Request) *string {
	if service.storeAPIURL == "" {
		return nil
	}
	cookie, err := request.Cookie("store_session")
	if err != nil || cookie.Value == "" {
		return nil
	}
	endpoint, err := url.JoinPath(service.storeAPIURL, "/api/auth/me")
	if err != nil {
		return nil
	}
	probe, err := http.NewRequestWithContext(ctx, http.MethodGet, endpoint, nil)
	if err != nil {
		return nil
	}
	probe.AddCookie(cookie)
	response, err := service.httpClient.Do(probe)
	if err != nil {
		return nil
	}
	defer response.Body.Close()
	if response.StatusCode != http.StatusOK {
		return nil
	}
	var account struct {
		ID string `json:"id"`
	}
	if json.NewDecoder(response.Body).Decode(&account) != nil || !idPattern.MatchString(account.ID) {
		return nil
	}
	return &account.ID
}

func weights(eventType string) (float64, string) {
	switch eventType {
	case "purchase":
		return 5, "co:purchase:"
	case "add_to_cart":
		return 3, "co:view:"
	case "view":
		return 1, "co:view:"
	case "search":
		return 0.5, "co:view:"
	default:
		return 0.25, "co:view:"
	}
}
