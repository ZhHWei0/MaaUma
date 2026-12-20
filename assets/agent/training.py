"""Configure training filters from the card catalog and find its avatar."""

import json
import logging
import time
import unicodedata
from pathlib import Path

from maa.agent.agent_server import AgentServer
from maa.context import Context
from maa.custom_action import CustomAction


LOG = logging.getLogger("maauma.training")
AGENT_PATH = Path(__file__).parent
IMAGE_PATH = AGENT_PATH.parent / "resource" / "image"


def training_filter(grades, skills, dimension):
    suitable = [name for name, grade in grades.items() if grade == "A"]
    awakening = skills.get(f"a_{dimension}_matching_skills", [])
    supplement = skills.get("supplemental_skill_review", {}).get("skill_and_a", {}).get(dimension, [])
    # Pick one A per group so the selected card passes whether the game
    # combines multiple options in the same group with AND or OR.
    return next((name for name in [*awakening, *supplement, *suitable] if name in suitable), None)


def spaced_pattern(text):
    return r"\s*".join(text)


def normalize(text):
    return "".join(unicodedata.normalize("NFKC", text).split())


@AgentServer.custom_action("TrainingEnablePlan")
class TrainingEnablePlan(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        node = context.get_node_data("自动养成_我的参赛计划") or {}
        plan = normalize(node.get("attach", {}).get("plan", ""))
        if not plan or plan == "{参赛计划名称}":
            LOG.error("未填写参赛计划名称")
            return False
        deadline = time.monotonic() + json.loads(argv.custom_action_param)["timeout_ms"] / 1000
        while not context.tasker.stopping and time.monotonic() < deadline:
            job = context.tasker.controller.post_screencap().wait()
            if not job.succeeded or context.tasker.stopping:
                return False
            image = job.get()
            names = context.run_recognition("自动养成_参赛计划名称", image)
            candidates = names.filtered_results if names and names.hit else ()
            for item in candidates:
                if normalize(item.text) != plan:
                    continue
                # At 720p the enable button is 113px below the title, save is only 50px below.
                cy = item.box[1] + item.box[3] // 2 + 113
                if cy + 25 > 1118:
                    continue
                key = "自动养成_启用参赛计划"
                roi = [516, cy - 25, 166, 50]
                button = context.run_recognition(key, image, {key: {"recognition": {"param": {"roi": roi}}}})
                if button and button.hit and not context.tasker.stopping and time.monotonic() < deadline:
                    box = tuple(button.filtered_results[0].box)
                    LOG.info("启用参赛计划：%s，按钮：%s", plan, box)
                    result = context.run_action(key, box=box)
                    return bool(result and result.success)
            if context.tasker.stopping or time.monotonic() >= deadline:
                break
            result = context.run_action("自动养成_滑动参赛计划")
            if not result or not result.success:
                return False
        LOG.warning("参赛计划查找停止或超时：%s", plan)
        return False


@AgentServer.custom_action("TrainingFindDeck")
class TrainingFindDeck(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        node = context.get_node_data("自动养成_查找卡组") or {}
        deck = normalize(node.get("attach", {}).get("deck", ""))
        if not deck or deck == "{卡组名称}":
            LOG.error("未填写自定义卡组名称")
            return False
        deadline = time.monotonic() + json.loads(argv.custom_action_param)["timeout_ms"] / 1000
        while not context.tasker.stopping and time.monotonic() < deadline:
            job = context.tasker.controller.post_screencap().wait()
            if not job.succeeded or context.tasker.stopping:
                return False
            match = context.run_recognition("自动养成_卡组名称", job.get())
            if context.tasker.stopping or time.monotonic() >= deadline:
                break
            if match and match.hit:
                parts = sorted(match.filtered_results, key=lambda item: item.box[0])
                if normalize("".join(item.text for item in parts)) == deck:
                    LOG.info("已找到卡组：%s", deck)
                    return True
            if deadline - time.monotonic() <= 0.7:
                break
            action = context.run_action("自动养成_上一卡组")
            if not action or not action.success:
                return False
        LOG.warning("卡组查找停止或超时：%s", deck)
        return False


@AgentServer.custom_action("TrainingConfigureSelection")
class TrainingConfigureSelection(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        try:
            config = context.get_node_data("自动养成_马娘配置") or {}
            character = config.get("attach", {}).get("character", "")
            aptitudes = json.loads((AGENT_PATH / "training_aptitudes.json").read_text(encoding="utf-8"))["characters"]
            card = aptitudes.get(character)
            if not card:
                LOG.error("No training aptitude data for %r", character)
                return False
            # The imported Windows filenames use a full-width slash in card nicknames.
            file_stem = character.replace("/", "／")
            template = f"自动养成/头像/{file_stem}.png"
            if not (IMAGE_PATH / template).is_file():
                LOG.error("Missing training avatar for %s: %s", character, template)
                return False
            skills = json.loads((AGENT_PATH / "training_awakening_skills.json").read_text(encoding="utf-8"))["characters"].get(character, {})
            distance = training_filter(card["distance"], skills, "distances")
            style = training_filter(card["running_style"], skills, "running_styles")
            if not distance or not style or context.tasker.stopping:
                LOG.error("Training filters unavailable: card=%s distance=%s style=%s", character, distance, style)
                return False
            LOG.info("Training selection: card=%s distance=%s style=%s", character, distance, style)
            return context.override_pipeline({
                "自动养成_选择距离适性": {"recognition": {"param": {"expected": [f"^{spaced_pattern(distance)}$"]}}},
                "自动养成_选择跑法适性": {"recognition": {"param": {"expected": [f"^{spaced_pattern(style)}$"]}}},
                "自动养成_识别马娘头像": {"recognition": {"param": {"template": [template]}}},
                "自动养成_校验已选马娘名字": {"recognition": {"param": {"expected": [spaced_pattern(character.split("[", 1)[0])]}}},
            })
        except Exception:
            LOG.exception("Training card setup failed")
            return False


@AgentServer.custom_action("TrainingFindAvatar")
class TrainingFindAvatar(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        try:
            params = json.loads(argv.custom_action_param)
            avatar_node = params["avatar_node"]
            node = context.get_node_data(avatar_node) or {}
            x, y, width, height = node["recognition"]["param"]["roi"]
            column_width = width // 5
            deadline = time.monotonic() + params["timeout_ms"] / 1000

            def running():
                return not context.tasker.stopping and time.monotonic() < deadline

            while running():
                job = context.tasker.controller.post_screencap().wait()
                if not job.succeeded or not running():
                    return False
                image = job.get()
                best = None
                for column in range(5):
                    if not running():
                        return False
                    roi = [x + column * column_width, y, column_width, height]
                    match = context.run_recognition(avatar_node, image, {avatar_node: {"recognition": {"param": {"roi": roi}}}})
                    if match and match.hit:
                        candidate = match.filtered_results[0]
                        if best is None or candidate.score > best.score:
                            best = candidate
                if not running():
                    break
                if best is not None:
                    LOG.info("Training avatar matched: score=%.3f box=%s", best.score, best.box)
                    result = context.run_action(params["click_node"], box=tuple(best.box))
                    return bool(result and result.success)
                if params.get("visible_only"):
                    LOG.info("Target not visible; opening training filters")
                    return False  # The initial check routes misses to the filter via on_error.
                if deadline - time.monotonic() < 0.6:
                    break
                result = context.run_action(params["swipe_node"])
                if not result or not result.success:
                    LOG.error("Training avatar list swipe failed")
                    return False
            LOG.warning("Training avatar search stopped or timed out after %s ms", params["timeout_ms"])
            return False
        except Exception:
            LOG.exception("Training avatar search failed")
            return False
