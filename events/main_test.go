package main

import (
	"testing"
	"time"
)

func TestValidateEvent(t *testing.T) {
	user := "123e4567-e89b-12d3-a456-426614174000"
	valid := storeEvent{EventID: "123e4567-e89b-12d3-a456-426614174001", EventType: "view", SessionID: "session-123", UserID: &user, ProductID: "sku-001", OccurredAt: time.Now()}
	if err := validateEvent(valid); err != nil {
		t.Fatalf("valid event rejected: %v", err)
	}
	valid.EventType = "purchase"
	if err := validateEvent(valid); err != nil {
		t.Fatalf("purchase event rejected by schema validator: %v", err)
	}
	valid.EventType = "delete"
	if validateEvent(valid) == nil {
		t.Fatal("unknown event type accepted")
	}
	valid.EventType = "view"
	valid.OccurredAt = time.Now().Add(time.Hour)
	if validateEvent(valid) == nil {
		t.Fatal("future event accepted")
	}
}

func TestIsUUID(t *testing.T) {
	if !isUUID("123e4567-e89b-12d3-a456-426614174000") || isUUID("not-a-uuid") {
		t.Fatal("UUID validation failed")
	}
}
