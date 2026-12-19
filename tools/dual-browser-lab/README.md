# Local dual browser lab

Run `python runner.py` and open the printed loopback URL. Requires Python Playwright and its Chromium installation (`python -m playwright install chromium`). Start runs two independent headless Chromium processes against an in-memory relay for 80 ticks. Stop requests cleanup. No user profile is loaded, no external page requests are allowed, and errors are recorded by category only. There is no automatic reconnect.

This is a Chromium diagnostic harness for the 3F Browser repository. It does not exercise the installed 3F CefSharp application or its extensions. The charts display sampled frame counters, send/receive events and JavaScript errors. Run `python -m unittest test_runner` from this directory for unit tests.
