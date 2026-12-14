import unittest
from pathlib import Path

import yaml


class WindowsReleaseWorkflowTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        workflow = Path(__file__).resolve().parents[2] / ".github/workflows/windows-dotnet.yml"
        cls.jobs = yaml.safe_load(workflow.read_text(encoding="utf-8"))["jobs"]

    def test_release_requires_the_development_and_surface_parity_gates(self):
        release = self.jobs["windows_release_package"]
        pending = list(release["needs"])
        dependencies = set()
        while pending:
            job = pending.pop()
            if job in dependencies:
                continue
            dependencies.add(job)
            pending.extend(self.jobs[job].get("needs", []))
        required = {
            "browser_review_tests", "localhost_tests", "settings_effect_tests",
            "overlay_evidence_contract_tests", "windows_static_validation", "windows_build",
            "windows_tests", "dotnet_coverage", "javascript_coverage",
            "screenshot_manifest_parity", "browser_review_screenshots", "localhost_screenshots",
            "windows_overlay_screenshots", "windows_installer_screenshots", "windows_publish_dry_run",
        }
        self.assertEqual(set(), required - dependencies)
        self.assertNotIn("always()", release["if"])

    def test_packages_are_launched_before_any_artifact_upload(self):
        for job, argument in (
            ("windows_publish_dry_run", "--publish-directory"),
            ("windows_release_package", "--package-zip"),
        ):
            with self.subTest(job=job):
                steps = self.jobs[job]["steps"]
                smoke = next(i for i, step in enumerate(steps)
                             if "smoke_windows_package.py" in step.get("run", ""))
                upload = next(i for i, step in enumerate(steps)
                              if step.get("uses", "").startswith("actions/upload-artifact@"))
                self.assertLess(smoke, upload)
                self.assertIn(argument, steps[smoke]["run"])
                self.assertFalse(steps[smoke].get("continue-on-error", False))
                self.assertNotIn("if", steps[smoke])

    def test_msi_upgrade_blocks_publishing_a_pr_installer(self):
        steps = self.jobs["windows_publish_dry_run"]["steps"]
        upgrade = next(i for i, step in enumerate(steps) if "--prior-msi" in step.get("run", ""))
        upload = next(i for i, step in enumerate(steps) if step["name"] == "Upload Windows PR test installer")
        self.assertLess(upgrade, upload)
        self.assertIn("--expected-version", steps[upgrade]["run"])
        self.assertFalse(steps[upgrade].get("continue-on-error", False))
        self.assertNotIn("if", steps[upgrade])

    def test_lap_group_manifests_execute_on_every_surface_and_gate_parity(self):
        for job, surface in (
            ("browser_review_screenshots", "browserReview"),
            ("localhost_screenshots", "localhostObs"),
            ("windows_overlay_screenshots", "windowsNative"),
        ):
            with self.subTest(job=job):
                steps = self.jobs[job]["steps"]
                run = next(step["run"] for step in steps
                           if "--suite track-map-lap-group-manifests" in step.get("run", ""))
                self.assertIn(f"--surface {surface}", run)
                self.assertIn("track-map-scenario-execution.json", run)
        parity = self.jobs["screenshot_manifest_parity"]["steps"]
        compare = next(step["run"] for step in parity
                       if "--suite track-map-lap-group-manifests" in step.get("run", ""))
        self.assertIn("--input-name track-map-scenario-execution.json", compare)
        self.assertIn('[ "$track_map_scenario_status" -ne 0 ]', compare)
