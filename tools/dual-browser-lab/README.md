# Local dual browser lab

Run `python runner.py` and open the printed loopback URL. Requires Python Playwright and its Chromium installation (`python -m playwright install chromium`). Start runs two independent headless Chromium processes against an in-memory relay for 80 ticks. Stop requests cleanup. No user profile is loaded, no external page requests are allowed, and errors are recorded by category only. There is no automatic reconnect.

Atlas uses this runner as its shared backend. It verifies the normalized source SHA-256 before loading it and refuses to start if the file is missing or changed. The default location is the sibling `3F.Browser` repository. Review changes with a scoped BBS reservation and audited `bbs_apply`, then update the Atlas pin through a separate scoped reservation and run both test suites. Never silently refresh the pin.

The runtime is Playwright Chromium. This does not verify the installed 3F CefSharp application or extensions. A future CefSharp backend needs independent runtime evidence before changing that designation.

Run `python -m unittest test_runner` from this directory for unit tests.
