import unittest
from runner import Lab

class LabTests(unittest.TestCase):
    def test_events_are_bounded(self):
        lab = Lab()
        for i in range(1100):
            lab.record("host", "frame", i)
        self.assertEqual(len(lab.snapshot()["events"]), 1000)

    def test_stop_and_snapshot(self):
        lab = Lab()
        lab.stop()
        self.assertTrue(lab.stop_event.is_set())
        self.assertFalse(lab.snapshot()["running"])

    def test_duplicate_start_rejected(self):
        lab = Lab()
        lab.running = True
        self.assertFalse(lab.start())

if __name__ == "__main__":
    unittest.main()
