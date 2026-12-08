package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"regexp"
	"strings"
	"time"
)

var sessionPattern = regexp.MustCompile(`^[A-Za-z0-9_-]{16,128}$`)

type ActivityEvent struct {
	ID         string    `json:"id"`
	Type       string    `json:"type"`
	SessionID  string    `json:"sessionId"`
	UserID     *string   `json:"userId"`
	ProductID  *string   `json:"productId"`
	Query      *string   `json:"query"`
	OccurredAt time.Time `json:"occurredAt"`
}

func (event *ActivityEvent) Validate(now time.Time) error {
	if !isUUID(event.ID) {
		return errors.New("event id must be a UUID")
	}
	if event.Type != "view" && event.Type != "search" && event.Type != "add_to_cart" &&
		event.Type != "remove_from_cart" && event.Type != "purchase" {
		return errors.New("unsupported event type")
	}
	if !sessionPattern.MatchString(event.SessionID) {
		return errors.New("sessionId must be 16–128 URL-safe characters")
	}
	if event.UserID != nil && !isUUID(*event.UserID) {
		return errors.New("userId must be a UUID")
	}
	if event.Type == "search" {
		if event.Query == nil || strings.TrimSpace(*event.Query) == "" || len(*event.Query) > 120 {
			return errors.New("search events require a query up to 120 characters")
		}
		clean := strings.Map(func(character rune) rune {
			if character < 32 || character == 127 {
				return -1
			}
			return character
		}, *event.Query)
		event.Query = &clean
	} else if event.ProductID == nil || !isUUID(*event.ProductID) {
		return errors.New("this event type requires a valid productId")
	}
	if event.Type == "purchase" && event.UserID == nil {
		return errors.New("purchase events require a signed-in user")
	}
	if event.OccurredAt.IsZero() || event.OccurredAt.After(now.Add(5*time.Minute)) ||
		event.OccurredAt.Before(now.Add(-365*24*time.Hour)) {
		return errors.New("occurredAt must be within the last 365 days and not in the future")
	}
	return nil
}

func isUUID(value string) bool {
	if len(value) != 36 || value[8] != '-' || value[13] != '-' || value[18] != '-' || value[23] != '-' {
		return false
	}
	for index, character := range value {
		if index == 8 || index == 13 || index == 18 || index == 23 {
			continue
		}
		if !(character >= '0' && character <= '9') && !(character >= 'a' && character <= 'f') &&
			!(character >= 'A' && character <= 'F') {
			return false
		}
	}
	return true
}

func (event ActivityEvent) Marshal() (string, error) {
	encoded, err := json.Marshal(event)
	if err != nil {
		return "", fmt.Errorf("marshal activity event: %w", err)
	}
	return string(encoded), nil
}
