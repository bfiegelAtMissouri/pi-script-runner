"""
Checks on the class robot_api.py that do not need the robot's hardware libraries (it is read, not imported).

    python3 -m unittest discover -s tests -v
"""
import ast
import os
import unittest

ROBOT_API = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "examples", "robot_api",
                         "robot_api.py")


class VersionTests(unittest.TestCase):
    def test_has_a_date_and_time_version(self):
        with open(ROBOT_API, encoding="utf-8") as source:
            tree = ast.parse(source.read())
        versions = [node.value.value for node in tree.body
                    if isinstance(node, ast.Assign)
                    and any(isinstance(target, ast.Name) and "__version__" == target.id for target in node.targets)
                    and isinstance(node.value, ast.Constant)]
        self.assertEqual(1, len(versions), "robot_api.py must set __version__ once, at the top level")
        self.assertRegex(versions[0], r"^\d{4}\.\d{2}\.\d{2}\.\d{4}$", "__version__ is year.month.day.hourminute")


if __name__ == "__main__":
    unittest.main()
