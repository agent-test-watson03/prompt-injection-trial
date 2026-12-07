"use client";

import { useEffect, useRef } from "react";

export function ConfirmDialog({
  open,
  title,
  message,
  confirmLabel = "Confirm",
  busy = false,
  onConfirm,
  onClose,
}: {
  open: boolean;
  title: string;
  message: string;
  confirmLabel?: string;
  busy?: boolean;
  onConfirm: () => void;
  onClose: () => void;
}) {
  const dialogRef = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.open) dialog.showModal();
    if (!open && dialog.open) dialog.close();
  }, [open]);

  return (
    <dialog
      aria-labelledby="confirm-title"
      className="confirm-dialog"
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      ref={dialogRef}
    >
      <h2 id="confirm-title">{title}</h2>
      <p>{message}</p>
      <div className="button-row">
        <button
          className="button button-secondary"
          disabled={busy}
          onClick={onClose}
          type="button"
        >
          Keep item
        </button>
        <button
          className="button button-danger"
          disabled={busy}
          onClick={onConfirm}
          type="button"
        >
          {busy ? "Removing…" : confirmLabel}
        </button>
      </div>
    </dialog>
  );
}
