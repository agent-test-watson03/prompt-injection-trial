package main

import (
	"bufio"
	"context"
	"fmt"
	"io"
	"net"
	"net/url"
	"strconv"
	"strings"
	"time"
)

type RedisClient struct {
	address  string
	password string
	database int
	prefix   string
}

func NewRedisClient(redisURL string) (*RedisClient, error) {
	parsed, err := url.Parse(redisURL)
	if err != nil || parsed.Scheme != "redis" || parsed.Host == "" {
		return nil, fmt.Errorf("REDIS_URL must be a valid redis:// address")
	}
	database := 0
	if path := strings.TrimPrefix(parsed.Path, "/"); path != "" {
		database, err = strconv.Atoi(path)
		if err != nil || database < 0 {
			return nil, fmt.Errorf("REDIS_URL database path must be a non-negative integer")
		}
	}
	password, _ := parsed.User.Password()
	return &RedisClient{address: parsed.Host, password: password, database: database, prefix: "smartstore:"}, nil
}

const trackScript = `
local saved = redis.call('SET', KEYS[1], '1', 'NX', 'EX', 604800)
if not saved then return 0 end
if ARGV[4] ~= '1' then
  local hits = redis.call('INCR', KEYS[2])
  if hits == 1 then redis.call('EXPIRE', KEYS[2], 60) end
  if hits > 120 then redis.call('DEL', KEYS[1]); return -1 end
end
redis.call('LPUSH', KEYS[3], ARGV[1])
redis.call('LTRIM', KEYS[3], 0, 199)
redis.call('EXPIRE', KEYS[3], 7776000)
if ARGV[2] ~= '0' then redis.call('ZINCRBY', KEYS[4], ARGV[2], ARGV[3]) end
redis.call('PUBLISH', KEYS[5], ARGV[1])
return 1
`

func (client *RedisClient) Accept(ctx context.Context, event ActivityEvent, skipRateLimit bool) (int64, error) {
	encoded, err := event.Marshal()
	if err != nil {
		return 0, err
	}
	actor := "session:" + event.SessionID
	if event.UserID != nil {
		actor = "user:" + *event.UserID
	}
	weight := "0"
	productID := ""
	if event.ProductID != nil {
		productID = *event.ProductID
		switch event.Type {
		case "view":
			weight = "1"
		case "add_to_cart":
			weight = "3"
		case "purchase":
			weight = "5"
		}
	}
	minute := time.Now().UTC().Format("200601021504")
	skipFlag := "0"
	if skipRateLimit {
		skipFlag = "1"
	}
	keys := []string{
		client.prefix + "dedupe:" + event.ID,
		client.prefix + "rate:" + event.SessionID + ":" + minute,
		client.prefix + "history:" + actor,
		client.prefix + "products:popular",
		client.prefix + "live:" + event.SessionID,
	}
	result, err := client.command(ctx, "EVAL", trackScript, strconv.Itoa(len(keys)),
		keys[0], keys[1], keys[2], keys[3], keys[4], encoded, weight, productID, skipFlag)
	if err != nil {
		return 0, err
	}
	count, ok := result.(int64)
	if !ok {
		return 0, fmt.Errorf("Redis returned an unexpected event result")
	}
	return count, nil
}

func (client *RedisClient) History(ctx context.Context, actor string) ([]string, error) {
	result, err := client.command(ctx, "LRANGE", client.prefix+"history:"+actor, "0", "199")
	if err != nil {
		return nil, err
	}
	values, ok := result.([]any)
	if !ok {
		return nil, fmt.Errorf("Redis returned an unexpected history response")
	}
	history := make([]string, 0, len(values))
	for _, value := range values {
		if encoded, valid := value.(string); valid {
			history = append(history, encoded)
		}
	}
	return history, nil
}

func (client *RedisClient) Popular(ctx context.Context, limit int) ([]string, error) {
	result, err := client.command(ctx, "ZREVRANGE", client.prefix+"products:popular", "0", strconv.Itoa(limit-1))
	if err != nil {
		return nil, err
	}
	values, ok := result.([]any)
	if !ok {
		return nil, fmt.Errorf("Redis returned an unexpected popularity response")
	}
	products := make([]string, 0, len(values))
	for _, value := range values {
		if productID, valid := value.(string); valid {
			products = append(products, productID)
		}
	}
	return products, nil
}

func (client *RedisClient) Ping(ctx context.Context) error {
	result, err := client.command(ctx, "PING")
	if err != nil {
		return err
	}
	if result != "PONG" {
		return fmt.Errorf("Redis health check failed")
	}
	return nil
}

func (client *RedisClient) Subscribe(ctx context.Context, channel string) (net.Conn, *bufio.Reader, error) {
	connection, err := (&net.Dialer{Timeout: 2 * time.Second}).DialContext(ctx, "tcp", client.address)
	if err != nil {
		return nil, nil, err
	}
	reader := bufio.NewReader(connection)
	if err := client.authenticate(ctx, connection, reader); err != nil {
		_ = connection.Close()
		return nil, nil, err
	}
	if err := writeCommand(connection, "SUBSCRIBE", client.prefix+"live:"+channel); err != nil {
		_ = connection.Close()
		return nil, nil, err
	}
	if _, err := readResponse(reader); err != nil {
		_ = connection.Close()
		return nil, nil, err
	}
	go func() {
		<-ctx.Done()
		_ = connection.Close()
	}()
	return connection, reader, nil
}

func (client *RedisClient) command(ctx context.Context, arguments ...string) (any, error) {
	connection, err := (&net.Dialer{Timeout: 2 * time.Second}).DialContext(ctx, "tcp", client.address)
	if err != nil {
		return nil, err
	}
	defer connection.Close()
	_ = connection.SetDeadline(time.Now().Add(3 * time.Second))
	reader := bufio.NewReader(connection)
	if err := client.authenticate(ctx, connection, reader); err != nil {
		return nil, err
	}
	if err := writeCommand(connection, arguments...); err != nil {
		return nil, err
	}
	return readResponse(reader)
}

func (client *RedisClient) authenticate(ctx context.Context, connection net.Conn, reader *bufio.Reader) error {
	if client.password != "" {
		if err := writeCommand(connection, "AUTH", client.password); err != nil {
			return err
		}
		if _, err := readResponse(reader); err != nil {
			return err
		}
	}
	if client.database != 0 {
		if err := writeCommand(connection, "SELECT", strconv.Itoa(client.database)); err != nil {
			return err
		}
		if _, err := readResponse(reader); err != nil {
			return err
		}
	}
	return nil
}

func writeCommand(writer io.Writer, arguments ...string) error {
	if _, err := fmt.Fprintf(writer, "*%d\r\n", len(arguments)); err != nil {
		return err
	}
	for _, argument := range arguments {
		if _, err := fmt.Fprintf(writer, "$%d\r\n%s\r\n", len(argument), argument); err != nil {
			return err
		}
	}
	return nil
}

func readResponse(reader *bufio.Reader) (any, error) {
	prefix, err := reader.ReadByte()
	if err != nil {
		return nil, err
	}
	line, err := reader.ReadString('\n')
	if err != nil {
		return nil, err
	}
	line = strings.TrimSuffix(strings.TrimSuffix(line, "\n"), "\r")
	switch prefix {
	case '+':
		return line, nil
	case '-':
		return nil, fmt.Errorf("Redis error: %s", line)
	case ':':
		return strconv.ParseInt(line, 10, 64)
	case '$':
		length, parseErr := strconv.Atoi(line)
		if parseErr != nil || length < -1 {
			return nil, fmt.Errorf("invalid Redis bulk length")
		}
		if length == -1 {
			return nil, nil
		}
		buffer := make([]byte, length+2)
		if _, err := io.ReadFull(reader, buffer); err != nil {
			return nil, err
		}
		return string(buffer[:length]), nil
	case '*':
		count, parseErr := strconv.Atoi(line)
		if parseErr != nil || count < -1 {
			return nil, fmt.Errorf("invalid Redis array length")
		}
		if count == -1 {
			return nil, nil
		}
		values := make([]any, count)
		for index := range values {
			values[index], err = readResponse(reader)
			if err != nil {
				return nil, err
			}
		}
		return values, nil
	default:
		return nil, fmt.Errorf("unsupported Redis response type %q", prefix)
	}
}
