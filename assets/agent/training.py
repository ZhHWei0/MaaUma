"""Configure training filters from the card catalog and find its avatar."""

import json
import logging
import re
import time
import unicodedata
from pathlib import Path

import numpy as np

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


def match_trained_card(results, cards):
    def key(text):
        return "".join(c for c in unicodedata.normalize("NFKD", text.casefold()) if c.isalnum())

    # Only use the two lines beside the portrait, excluding the header and stars.
    lines = sorted((i for i in results if i.box[0] >= 145 and i.box[1] >= 285),
                   key=lambda i: (i.box[1], i.box[0]))
    for line in reversed(lines):
        name = key(line.text)
        candidates = [card for card in cards if key(card.partition("[")[0]) == name]
        if len(candidates) == 1:
            return candidates[0]
        if candidates:
            title = key("".join(i.text for i in sorted(lines, key=lambda i: i.box[0])
                                if i.box[1] < line.box[1] - 10))
            matches = [card for card in candidates if key(card.partition("[")[2]) == title]
            return matches[0] if len(matches) == 1 else None
    return None


@AgentServer.custom_action("TrainingReadResult")
class TrainingReadResult(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        cards = json.loads((AGENT_PATH / "training_aptitudes.json").read_text(encoding="utf-8"))["characters"]
        results = argv.reco_detail.filtered_results
        card = match_trained_card(results, cards)
        if not card:
            LOG.warning("无法确定本次养成马娘：%s", [i.text for i in results])
            return False
        LOG.info("本次养成马娘：%s", card)
        return context.override_pipeline({argv.node_name: {"attach": {"character": card}}})


def skill_allowed(text, allowed):
    text = normalize(text)
    for tag in re.split(r"[<〈《＜]|战术[:：]?|距离[:：]", text)[1:]:
        tag = re.split(r"[>〉》]", tag)[0]
        if not tag:
            continue
        limits = set(re.findall("短距离|中距离|长距离|英里|领跑|跟前|居中|后追", tag))
        if not limits.intersection(allowed):
            return False
    return True


def skill_number(lines):
    values = [normalize(i.text).replace(",", "") for i in lines]
    numbers = [int(v) for v in values if v.isdecimal()]
    return numbers[0] if len(numbers) == 1 else None


def gold_skills(image, lines, buttons, allowed, points):
    # Coordinates are for the 720-wide controller screenshot. Anchor each row
    # on its own plus; partial descriptions must wait until after scrolling.
    for button in sorted(buttons, key=lambda b: b.box[1]):
        x, y, w, h = button.box
        cy = y + h // 2
        if not 476 + 74 <= cy <= 1032 - 80:
            continue
        row = sorted((i for i in lines if abs(i.box[1] + i.box[3] // 2 - cy) < 82),
                     key=lambda i: (i.box[1], i.box[0]))
        if any("已获得" in normalize(i.text) for i in row):
            continue
        if image[y:y+h, x:x+w, 1].mean() < 145:
            continue
        # Keep the price box left of the plus, excluding the discount above it.
        cost = skill_number(i for i in row if x - 95 <= i.box[0] < x
                            and abs(i.box[1] + i.box[3] // 2 - cy) <= 18)
        if cost is None or cost > points:
            continue
        title = [i.text for i in row if 123 <= i.box[0] < 485 and i.box[1] < cy - 35]
        desc = [i.text for i in row if 123 <= i.box[0] < 485 and i.box[1] >= cy - 35]
        if not title or not desc or not skill_allowed("".join(desc), allowed):
            continue
        # Gold backgrounds vary in artwork but share a bright orange palette (BGR).
        b, g, r = image[cy-30:cy+36, 53:118].transpose(2, 0, 1)
        if ((r > 235) & (g > 112) & (g < 232) & (b < 108)).mean() >= 0.32:
            yield normalize("".join(title)), tuple(button.box), cost


@AgentServer.custom_action("TrainingGoldSkills")
class TrainingGoldSkills(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        node = context.get_node_data("自动养成_识别本次养成马娘") or {}
        name = node.get("attach", {}).get("character")
        cards = json.loads((AGENT_PATH / "training_aptitudes.json").read_text(encoding="utf-8"))["characters"]
        if name not in cards:
            LOG.error("缺少本次养成马娘，停止选择技能")
            return False
        allowed = {key for field in ("distance", "running_style")
                   for key, grade in cards[name][field].items() if grade == "A"}
        deadline = time.monotonic() + json.loads(argv.custom_action_param)["timeout_ms"] / 1000
        attempts = {}
        points = None
        misses = 0
        previous = None
        unchanged = 0
        while not context.tasker.stopping and time.monotonic() < deadline:
            job = context.tasker.controller.post_screencap().wait()
            if not job.succeeded or context.tasker.stopping:
                return False
            image = job.get()
            if points is None:
                balance = context.run_recognition("自动养成_剩余技能点", image)
                points = skill_number(balance.filtered_results) if balance and balance.hit else None
                if points is None:
                    misses += 1
                    if misses >= 3:
                        LOG.warning("无法读取剩余技能点，停止选择技能")
                        return False
                    time.sleep(0.4)
                    continue
                misses = 0
                LOG.info("当前剩余技能点：%d", points)
                if points <= 10:
                    return True
            text = context.run_recognition("自动养成_技能列表", image)
            if not text or not text.hit:
                time.sleep(0.4)
                continue
            plus = context.run_recognition("自动养成_技能加号", image)
            buttons = plus.filtered_results if plus and plus.hit else []
            if context.tasker.stopping or time.monotonic() >= deadline:
                break
            for title, box, cost in gold_skills(image, text.filtered_results, buttons, allowed, points):
                if attempts.get(title, 0) >= 3:
                    continue
                attempts[title] = attempts.get(title, 0) + 1
                LOG.info("选择金技能：%s %s 第%d次，所需%d，剩余%d", name, title, attempts[title], cost, points)
                result = context.run_action("自动养成_技能加号", box=box)
                points = None
                previous, unchanged = None, 0
                break
            else:
                page = image[476:1032:3, 45:490:3].astype(np.int16)
                unchanged = unchanged + 1 if previous is not None and np.abs(page - previous).mean() < 2 else 0
                if unchanged >= 2:
                    return True
                previous = page
                result = context.run_action("自动养成_滑动技能")
            if not result or not result.success:
                return False
        return False


def evolution_targets(image, arrows):
    # Each original skill has one arrow strip, even when it offers two branches.
    for arrow in sorted(arrows, key=lambda item: item.box[1]):
        _, top, _, height = arrow.box
        y = top + height // 2 + 114
        if y + 15 >= 1040:
            continue
        # Sample the gradient away from the icon, text and info button.
        b, g, r = image[y-15:y+15, 525:610].astype(np.int16).transpose(2, 0, 1)
        pink = (r >= 225) & (r - b >= 10) & (b - g >= 15)
        if pink.mean() >= 0.60:
            yield (340, y, 1, 1)


def scenario_targets(image, arrows):
    for _, y, _, _ in evolution_targets(image, arrows):
        # The scenario checkbox is level with the arrows, not the pink card.
        cy = y - 114
        mark = image[cy-15:cy+16, 40:71].astype(np.int16)
        low = mark.min(axis=2)
        gray = (mark.max(axis=2) - low < 15) & (low > 145) & (low < 225)
        if gray.mean() >= 0.12:
            yield (55, cy, 1, 1)


@AgentServer.custom_action("TrainingEvolveScenarioSkills")
class TrainingEvolveScenarioSkills(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        previous = None
        clicked_rows = set()
        deadline = time.monotonic() + 30
        while not context.tasker.stopping and time.monotonic() < deadline:
            job = context.tasker.controller.post_screencap().wait()
            if not job.succeeded or context.tasker.stopping:
                return False
            image = job.get()
            quota = context.run_recognition("自动养成_剩余进化名额", image)
            text = "".join(normalize(i.text) for i in quota.filtered_results) if quota and quota.hit else ""
            counts = re.findall(r"\d+", text)
            remaining = int(counts[0]) if len(counts) == 1 else None
            if remaining == 0:
                return True
            match = context.run_recognition("自动养成_进化箭头", image)
            arrows = match.filtered_results if match and match.hit else []
            target = next(scenario_targets(image, arrows), None)
            if target:
                if any(abs(target[1] - row) < 20 for row in clicked_rows):
                    LOG.warning("剧本进化勾选状态未变化，停止重复点击")
                    return False
                clicked_rows.add(target[1])
                result = context.run_action("自动养成_点击进化卡片", box=target)
                if not result or not result.success:
                    return False
                if remaining == 1:
                    return True
                previous = None
                continue
            page = image[105:1040:4, 110:655:4].astype(np.int16)
            if previous is not None and np.abs(page - previous).mean() < 2:
                return bool(arrows and image[1160:1200, 399:460, 1].mean() > 165)
            previous = page
            clicked_rows.clear()
            result = context.run_action("自动养成_滑动进化列表")
            if not result or not result.success:
                return False
        return False


@AgentServer.custom_action("TrainingEvolveSkills")
class TrainingEvolveSkills(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        previous = None
        deadline = time.monotonic() + 30
        while not context.tasker.stopping and time.monotonic() < deadline:
            job = context.tasker.controller.post_screencap().wait()
            if not job.succeeded or context.tasker.stopping:
                return False
            image = job.get()
            # Disabled 确定 still passes OCR, but its green background is much darker.
            if image[1160:1200, 399:460, 1].mean() > 165:
                return True
            title = context.run_recognition("自动养成_技能进化选择", image)
            if not title or not title.hit:
                return False
            match = context.run_recognition("自动养成_进化箭头", image)
            arrows = match.filtered_results if match and match.hit else []
            for box in evolution_targets(image, arrows):
                if context.tasker.stopping:
                    return False
                result = context.run_action("自动养成_点击进化卡片", box=box)
                if not result or not result.success:
                    return False
            if arrows:
                job = context.tasker.controller.post_screencap().wait()
                if not job.succeeded or context.tasker.stopping:
                    return False
                image = job.get()
                if image[1160:1200, 399:460, 1].mean() > 165:
                    return True
            page = image[105:1040:4, 110:655:4].astype(np.int16)
            if previous is not None and np.abs(page - previous).mean() < 2:
                LOG.warning("进化列表未移动，确定仍未亮起，停止操作")
                return False
            previous = page
            result = context.run_action("自动养成_滑动进化列表")
            if not result or not result.success:
                return False
        return False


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
