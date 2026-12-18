package com.mcartable.protocol;

/** A message that is not valid JSON or does not match the protocol. */
public class ProtocolException extends Exception {
	public ProtocolException(String message) {
		super(message);
	}

	public ProtocolException(String message, Throwable cause) {
		super(message, cause);
	}
}
