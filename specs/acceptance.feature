Feature: WorksheetPack launch criteria

  Scenario: UX01 Build a mixed Class 4 week
    Given Maths is open for Class 4
    When I add 4 table-7 questions, 2 fractions and 2 maths stories
    And I select 7 days
    Then the summary shows 8 per day and 56 in total
    And returning to Mixed pack preserves its counts and table

  Scenario: UX02 Accessible changes
    Given a 320 pixel viewport and keyboard navigation
    When I change two topic counts in Mixed pack
    Then both counts remain visible and the updated total is announced
    And the preview action is reachable without horizontal scrolling

  Scenario: GEN01 Determinism and privacy
    Given a saved seeded pack
    When I practise, retry, change page, shuffle and reopen the save
    Then the reopened questions match the original print pages and keys
    And no learner responses, scores or private headings leave the browser

  Scenario: EXP01 Free day and midnight
    Given a seven-day mixed pack with 20 questions per day
    When I export a free copy at 23:59 IST
    Then the standard copy has 10 questions distributed round-robin
    And my full draft is unchanged
    And a new free seed is refused until 00:00 IST

  Scenario: SQL01 Concurrent purchases and response loss
    Given one Weekly credit remains
    When two different full packs are authorized concurrently
    Then exactly one pack is unlocked
    And retrying the winning pack after a lost response with different keys costs zero

  Scenario: EXP02 Render failure and downgrade
    Given I have ten Plus packs saved to my account
    When rendering fails before authorization
    Then no credit is consumed
    And after expiry all saves open but new saves above the free cap are blocked
    And a separate teacher copy is denied

  Scenario: ACC01 Ownership
    Given two adult accounts and a guest
    Then none can read another account's downloads, orders or notifications
    And only an MFA-authenticated administrator can read the usage report
    And cross-origin browser mutations are rejected

  Scenario: PAY01 Mode isolation
    Given Test Mode has an absent secret or a live key
    When an adult starts checkout
    Then no provider call, simulation or grant occurs
    And live reporting excludes every test transaction

  Scenario: PAY02 Ambiguous checkout
    Given the provider timed out after receiving an order
    When the adult retries
    Then reconcile the original reference before allowing another order
    And no redirect alone unlocks a workbook

  Scenario Outline: PAY03 Invalid payment evidence
    Given an order awaiting payment
    When the callback has <defect>
    Then no allowance changes
    Examples:
      | defect |
      | modified signed bytes |
      | incorrect paise amount |
      | wrong currency |
      | unrelated provider object |
      | uncaptured payment |
      | mismatched subscription plan |

  @provider
  Scenario: PAY04 Weekly purchase
    Given a signed-in adult completes a real Razorpay Test Mode link for 1900 paise
    When the verified paid event is delivered twice
    Then one Weekly credit appears and funds exactly one new workbook

  @provider
  Scenario: PAY05 Monthly lifecycle
    Given a verified 4900 paise Test Mode subscription charge
    When I export ten packs with teacher copies
    Then an eleventh new pack requires explicit use of another credit
    When the next test cycle is confirmed and an older event is replayed
    Then exactly ten fresh credits remain
    When I stop renewal
    Then paid access continues until the confirmed end and no further renewal occurs

  Scenario: PAY06 Refund and failed renewal
    Given an unspent Weekly credit and a failed Plus renewal
    When the Weekly payment is fully refunded
    Then only that Weekly credit is revoked
    And the failed renewal adds no credits

  Scenario: ADM01 Reconcile the funnel
    Given one adult buys both plans, exports one pack twice and returns on another IST date to export another
    When the administrator selects both dates excluding QA
    Then the report shows one buyer, two activations, two unique exports and one repeat user
    And drill-down explains the credit balance without child data

  Scenario: ADM03 Retire a plan
    When an administrator retires an offer
    Then new purchases are blocked and existing mandates keep their agreed terms
    And the audit history identifies actor, time and plan version

  Scenario: NTF01 Notification delivery
    Given a renewal arrives twice with email disabled
    Then one account inbox item appears and no email is sent
    When a verified adult opts into enabled email and a later renewal email fails
    Then the grant remains valid and the delivery is queued for retry

  Scenario: AWS01 Cost gate
    Given the proposed setup has unknown or positive incremental cost
    When deployment is requested
    Then the owner receives the cost breakdown before any resources are provisioned
    And unapproved deployment remains blocked

  Scenario: EXP03 Free download dialog
    Given a guest already used the daily credit
    When they request a different worksheet
    Then Unlock free copy is disabled with the midnight IST reset
    And Upgrade and Close are the only other actions
    And reopening the original worksheet remains free

  Scenario: LIB01 Dedicated saved library
    Given an adult saved a seeded pack
    When they open Saved packs
    Then only the library and New pack appear below navigation
    And Open restores the saved questions
    And Fresh week changes the seed without modifying the original
    And Delete requires confirmation

  Scenario: ACC02 Guest upgrade and identity
    Given a guest is building a worksheet
    When they choose Upgrade and sign in with a username, email or configured provider
    Then Plans opens with the draft preserved and no charge
    And My profile shows the current plan and Sign out
    And signing out hides signed-in saves without deleting them
