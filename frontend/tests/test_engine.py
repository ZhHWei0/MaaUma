import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "frontend"))
from catalog import resolve_task
from worker import execute_queue, report_pipeline_event, Cancelled


class CatalogueTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = json.loads((ROOT / "assets/interface.json").read_text(encoding="utf-8"))
        cls.tasks = {task["name"]: task for task in cls.data["task"]}

    def resolve(self, task, values=None):
        return resolve_task(self.data, self.tasks[task], values or {})[1]

    def test_all_default_tasks(self):
        for task in self.tasks.values():
            entry, overrides = resolve_task(self.data, task, {})
            self.assertEqual(entry, task["entry"])
            self.assertIsInstance(overrides, list)

    def test_training_tasks_are_independent(self):
        claim = self.resolve("领取养成", {"自动养成马娘": "invalid"})
        start = self.resolve("开启自动养成")
        self.assertTrue(any("自动养成_马娘配置" in patch for patch in start))
        self.assertFalse(any("自动养成_马娘配置" in patch for patch in claim))
        self.assertFalse(any("自动养成_养成结束" in patch for patch in start))
        self.assertEqual(claim[0]["自动养成_养成结束"]["next"], ["自动养成_点击前往养成"])

    def test_club_branches_do_not_mix(self):
        shoes = self.resolve("社团签到", {"捐赠请求类别": "跑鞋"})
        self.assertEqual(shoes, self.resolve("社团签到", {"捐赠请求类别": "跑鞋", "捐赠请求优胜锦旗": "invalid"}))
        self.assertNotEqual(shoes, self.resolve("社团签到", {"捐赠请求类别": "优胜锦旗"}))

    def test_test_task_keeps_base_patch(self):
        overrides = self.resolve("临时测试：传奇赛事选卡")
        self.assertEqual(overrides[0], self.tasks["临时测试：传奇赛事选卡"]["pipeline_override"])

    def test_training_deck(self):
        values = {"自定义卡组名称": "英里[1]+"}
        def deck():
            return next(p["自动养成_查找卡组"]["attach"]["deck"]
                        for p in self.resolve("开启自动养成", values) if "自动养成_查找卡组" in p)
        self.assertEqual(deck(), "卡组10")
        values["使用卡组"] = "自定义"
        self.assertEqual(deck(), "英里[1]+")
        values["使用卡组"] = "卡组1"
        self.assertEqual(deck(), "卡组1")
        values.update({"使用卡组": "自定义", "自定义卡组名称": " "})
        with self.assertRaises(ValueError):
            deck()

    def test_all_cases_resolve_when_reachable(self):
        def visit(task, name, selections):
            for case in self.data["option"][name].get("cases", []):
                values = dict(selections, **{name: case["name"]})
                overrides = self.resolve(task, values)
                if case.get("pipeline_override"):
                    self.assertIn(case["pipeline_override"], overrides, (task, name, case["name"]))
                for child in case.get("option", []):
                    visit(task, child, values)
        for task in self.tasks.values():
            for option in task.get("option", []):
                visit(task["name"], option, {"自定义卡组名称": "测试队", "自定义参赛计划名称": "测试计划"})


class FakeStop:
    def __init__(self, stopped=False): self.stopped = stopped
    def wait(self, seconds): self.stopped = True; return True
    def check(self):
        if self.stopped: raise Cancelled


class FakeJob:
    pending = False
    def __init__(self, running, succeeded): self.running, self.succeeded = running, succeeded
    def wait(self): return self


class FakeTasker:
    def __init__(self, running=False, succeeded=True):
        self.calls, self.stops = [], 0
        self.job = FakeJob(running, succeeded)
    def post_task(self, entry, overrides): self.calls.append(entry); return self.job
    def post_stop(self): self.stops += 1; self.job.running = False; return self.job


class PipelineProgressTests(unittest.TestCase):
    def test_only_confirmed_business_notices_reach_progress_once_per_task(self):
        logs, notices, seen = [], [], set()
        def push(event, name, task_id=1, focus=None):
            report_pipeline_event(event, {"task_id": task_id, "name": name, "focus": focus},
                                  lambda message, *_: logs.append(message), notices.append, seen)

        push("Node.PipelineNode.Starting", "团队竞技场_点击团队赛事")
        push("Node.Action.Succeeded", "团队竞技场_点击团队赛事", focus={"Node.Action.Succeeded": "点击完成"})
        push("Node.Recognition.Succeeded", "团队竞技场_竞技值不足")
        push("Node.Action.Failed", "团队竞技场_竞技值不足")
        self.assertEqual(notices, [])
        self.assertEqual(logs, ["执行：团队竞技场_点击团队赛事", "点击完成"])

        push("Node.Action.Succeeded", "团队竞技场_首次进入竞技值不足")
        push("Node.Action.Succeeded", "团队竞技场_竞技值不足")
        self.assertEqual(notices, ["团队竞技场：竞技值不足，不再参赛。"])
        push("Node.Action.Succeeded", "日常传奇赛事_入场券已用完", task_id=2)
        push("Node.Action.Succeeded", "团队竞技场_竞技值不足", task_id=3)
        self.assertEqual(notices[1:], ["传奇赛事：入场券已用完，不再参加传奇赛。", notices[0]])


class QueueTests(unittest.TestCase):
    queue = [("a", "a", []), ("b", "b", [])]
    log = staticmethod(lambda *args: None)

    def test_order(self):
        engine, stop = FakeTasker(), FakeStop()
        execute_queue(engine, self.queue, stop, stop.check, self.log)
        self.assertEqual(engine.calls, ["a", "b"])

    def test_failure_stops_the_queue(self):
        engine, stop = FakeTasker(succeeded=False), FakeStop()
        with self.assertRaises(RuntimeError): execute_queue(engine, self.queue, stop, stop.check, self.log)
        self.assertEqual(engine.calls, ["a"])

    def test_stop_during_task(self):
        engine, stop = FakeTasker(running=True), FakeStop()
        with self.assertRaises(Cancelled): execute_queue(engine, self.queue, stop, stop.check, self.log)
        self.assertEqual(engine.calls, ["a"])
        self.assertEqual(engine.stops, 1)

    def test_stop_before_task(self):
        engine, stop = FakeTasker(), FakeStop(stopped=True)
        with self.assertRaises(Cancelled): execute_queue(engine, self.queue, stop, stop.check, self.log)
        self.assertEqual(engine.calls, [])


if __name__ == "__main__":
    unittest.main()
