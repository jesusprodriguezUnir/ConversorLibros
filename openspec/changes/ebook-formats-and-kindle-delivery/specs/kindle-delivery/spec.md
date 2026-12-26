## Purpose

Sends library books to the user's Kindle through Amazon's Send to Kindle email address, one by one or in bulk, with a persistent queue and a delivery history.

## ADDED Requirements

### Requirement: Kindle configuration
`GET /api/kindle/settings` and `PUT /api/kindle/settings` MUST read and save the Kindle address, sender address, SMTP host, port, security mode and user name. The Kindle address MUST belong to `kindle.com` or one of its subdomains; any invalid value MUST return 400 with a Spanish message and leave the stored configuration unchanged.

#### Scenario: Valid configuration
- **GIVEN** a valid Kindle address and SMTP account
- **WHEN** the configuration is saved
- **THEN** a later read returns the same values except the password

#### Scenario: Address outside Amazon
- **GIVEN** a Kindle address on a domain other than `kindle.com`
- **WHEN** the configuration is saved
- **THEN** the response is 400 and the stored configuration is unchanged

### Requirement: Credential protection
The SMTP password MUST be stored encrypted for the current Windows user and MUST NOT appear in configuration files, API responses, logs or process arguments. The API MUST only report whether a password is stored. Saving the configuration without a password MUST keep the stored one.

#### Scenario: Read configuration
- **GIVEN** a stored SMTP password
- **WHEN** the configuration is requested
- **THEN** the response has `hasPassword` true and does not contain the password

#### Scenario: Credential from another user
- **GIVEN** a stored credential that the current Windows user cannot decrypt
- **WHEN** a delivery needs it
- **THEN** no message is sent and the user is asked in Spanish to enter the password again

### Requirement: Encrypted transport
The system MUST send credentials and books only over a TLS connection with a valid server certificate. When TLS cannot be established, the delivery MUST fail without sending the credentials.

#### Scenario: Server without TLS
- **GIVEN** an SMTP server that does not offer TLS
- **WHEN** a delivery is attempted
- **THEN** it fails with a Spanish message and no credentials are sent

### Requirement: Connection test
`POST /api/kindle/test` MUST connect and authenticate against the SMTP server without sending any message. It MUST return status 200 with `connected` and a Spanish `message`, also when the connection fails.

#### Scenario: Wrong password
- **GIVEN** a configuration with a wrong password
- **WHEN** the connection is tested
- **THEN** the response has status 200, `connected` false and a message about the credentials

### Requirement: Delivery requests
`POST /api/kindle/deliveries` MUST accept either a list of book ids or the whole library, and return 202 with the number of queued and skipped books. It MUST return 400 when the Kindle is not configured. The recipient MUST always be the configured Kindle address and MUST NOT be accepted from the request. A dry run MUST return the same numbers without queuing anything.

#### Scenario: Selection
- **GIVEN** a configured Kindle and three selected books with EPUB
- **WHEN** their delivery is requested
- **THEN** the response is 202 with three queued books

#### Scenario: Not configured
- **GIVEN** no Kindle configuration
- **WHEN** a delivery is requested
- **THEN** the response is 400 with a Spanish message pointing to Settings

### Requirement: Whole library delivery
A whole library delivery MUST queue every book that has an EPUB and whose current EPUB has not been sent to the configured Kindle address. Books without EPUB, already sent or already queued MUST be skipped and counted by reason.

#### Scenario: Partially sent library
- **GIVEN** ten books with EPUB, four of them already sent, and one book without EPUB
- **WHEN** the whole library is sent
- **THEN** six books are queued, four are skipped as already sent and one as having no EPUB

#### Scenario: Explicit resend
- **GIVEN** a book already sent
- **WHEN** the user requests that single book with the resend option
- **THEN** it is queued again

### Requirement: One book per message
Each delivery MUST send one message with one book attached as EPUB, pausing between consecutive messages. The failure of one book MUST NOT stop the rest of the queue, except when the server cannot be reached securely or rejects the credentials or the sending quota, in which case the queue MUST pause and keep the remaining books queued. If the connection is lost while a message is being transmitted, the queue MUST also pause, and that book MUST end as `failed` instead of being resent automatically, because it may have arrived.

#### Scenario: One book fails
- **GIVEN** three queued books and a server that rejects the second message
- **WHEN** the queue is processed
- **THEN** the first and third are sent and the second ends as `failed` with its reason

#### Scenario: Quota exceeded
- **GIVEN** a queue of books and a server that reports its sending quota is exhausted
- **WHEN** the next book is attempted
- **THEN** the queue pauses with a Spanish explanation and no book is lost from it

#### Scenario: Connection lost halfway
- **GIVEN** three queued books and a connection that drops while the second is being transmitted
- **WHEN** the queue is processed
- **THEN** the second ends as `failed` with its reason and the queue pauses with the third still queued

### Requirement: Size limit
Before sending, the system MUST compare the encoded message size with the lower of 50 MB and the limit announced by the SMTP server. A larger book MUST end as `too_large` without being transmitted, with a Spanish message suggesting Amazon's Send to Kindle web page.

#### Scenario: Book over the server limit
- **GIVEN** a server that announces a 25 MB limit and a book whose encoded message is 30 MB
- **WHEN** it is processed
- **THEN** the delivery ends as `too_large` and nothing is transmitted

### Requirement: Prepared copy
When Calibre is available, the system MUST send a temporary copy of the EPUB carrying the title, author and language from the catalog. Otherwise it MUST send the EPUB unchanged. The library EPUB MUST NOT be modified, and the temporary copy MUST be deleted when the delivery ends.

#### Scenario: Edited title
- **GIVEN** a book whose title was edited in the catalog and Calibre installed
- **WHEN** it is sent
- **THEN** the attached EPUB has the edited title and the library EPUB is unchanged

### Requirement: Persistent queue
Delivery state MUST survive a restart. After a restart, queued deliveries MUST remain paused until the user resumes them, and a delivery interrupted while sending MUST end as `failed` with an interruption reason instead of being resent automatically.

#### Scenario: Restart halfway
- **GIVEN** a bulk delivery with four books sent, one being sent and five queued
- **WHEN** the application restarts and the user resumes the queue
- **THEN** the five queued books are sent, the four sent books are not, and the interrupted one is shown as `failed`

### Requirement: Queue control and history
`GET /api/kindle/deliveries` MUST return the queue state and delivery history, `GET /api/kindle/deliveries/events` MUST stream changes, and `POST /api/kindle/deliveries/cancel` and `POST /api/kindle/deliveries/resume` MUST cancel the queued deliveries or resume a paused queue.

#### Scenario: Cancel a bulk delivery
- **GIVEN** a bulk delivery in progress
- **WHEN** it is cancelled
- **THEN** the remaining books end as `cancelled` and the sent ones keep their state

### Requirement: Honest delivery status
A delivery MUST be marked `sent` when the SMTP server accepts the message. The interface MUST explain that Amazon processes the book afterwards, that rejections arrive by email, and that the sender address must be in Amazon's approved list.

#### Scenario: Message accepted
- **GIVEN** a message accepted by the SMTP server
- **WHEN** its state is shown
- **THEN** it reads as sent to Amazon, not as received on the Kindle
